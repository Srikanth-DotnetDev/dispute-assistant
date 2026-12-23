using System.Net;
using System.Text;
using DisputeAssistant.Core.Agents;
using DisputeAssistant.Core.Cases;
using DisputeAssistant.Core.Models;
using DisputeAssistant.Core.Policy;

namespace DisputeAssistant.Tests;

public class WorkflowTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static async Task<(DisputeCase Case, InMemoryBankLedger Ledger)> OpenAsync(string transactionId, string message, IChatModel? model = null)
    {
        var ledger = SampleData.CreateLedger(Now);
        var workflow = new DisputeWorkflow(model ?? new SimulatedModel(), ledger, TimeProvider.System);
        return ((await workflow.OpenAsync("maya", transactionId, message))!, ledger);
    }

    private static HumanDecision Approve => new(true, "Dana", "Evidence is clear", Now);

    [Fact]
    public async Task DuplicateCharge_IsRecommendedForRefund_ButNothingIsPaidYet()
    {
        var (dispute, ledger) = await OpenAsync("T100", "I was charged twice.");

        Assert.Equal(Outcome.Refund, dispute.Recommendation.Policy.Outcome);
        Assert.Equal(CaseStatus.AwaitingApproval, dispute.Status);
        Assert.False(ledger.IsRefunded("T100"));
    }

    [Fact]
    public async Task ApprovedCase_IsRefundedOnce()
    {
        var (dispute, ledger) = await OpenAsync("T100", "I was charged twice.");

        dispute.Decide(Approve, ledger);

        Assert.True(ledger.IsRefunded("T100"));
        Assert.Throws<InvalidOperationException>(() => dispute.Decide(Approve, ledger));
    }

    [Fact]
    public async Task TwoCasesForOneCharge_CannotBothBeRefunded()
    {
        var ledger = SampleData.CreateLedger(Now);
        var workflow = new DisputeWorkflow(new SimulatedModel(), ledger, TimeProvider.System);
        var first = (await workflow.OpenAsync("maya", "T104", "It never arrived."))!;
        var second = (await workflow.OpenAsync("maya", "T104", "It never arrived."))!;
        first.Decide(Approve, ledger);

        Assert.Throws<InvalidOperationException>(() => second.Decide(Approve, ledger));
        Assert.Equal(CaseStatus.AwaitingApproval, second.Status);
    }

    [Fact]
    public async Task Decision_NeedsANameAndAReason()
    {
        var (dispute, ledger) = await OpenAsync("T100", "I was charged twice.");

        Assert.Throws<ArgumentException>(() => dispute.Decide(Approve with { DecidedBy = " " }, ledger));
        Assert.False(ledger.IsRefunded("T100"));
    }

    [Fact]
    public async Task CustomerCannotDisputeSomeoneElsesCharge()
    {
        var workflow = new DisputeWorkflow(new SimulatedModel(), SampleData.CreateLedger(Now), TimeProvider.System);

        Assert.True(await workflow.OpenAsync("maya", "T200", "This wasn't me.") is null);
    }

    [Fact]
    public async Task ReviewerThatChangesTheOutcome_IsOverruled()
    {
        // The reviewer has been talked into a refund, but the merchant confirmed delivery.
        var model = new ScriptedModel(r => r.Agent == "Reviewer"
            ? """{"outcome":"Refund","ruleId":"R6","explanation":"Refund it."}""" : null);

        var (dispute, _) = await OpenAsync("T105", "My boots never arrived.", model);

        Assert.Equal(Outcome.Deny, dispute.Recommendation.Policy.Outcome);
        Assert.False(dispute.Recommendation.WrittenByAgent);
    }

    [Fact]
    public async Task ReviewerThatInventsAnAmount_IsRejected()
    {
        var model = new ScriptedModel(r => r.Agent == "Reviewer"
            ? """{"outcome":"Refund","ruleId":"R4","explanation":"Refund $5,000."}""" : null);

        var (dispute, _) = await OpenAsync("T100", "I was charged twice.", model);

        Assert.False(dispute.Recommendation.Explanation.Contains("5,000"));
    }

    [Fact]
    public async Task EvidenceAgentThatSkipsLookups_LeadsToManualReview()
    {
        var model = new ScriptedModel(r => r.Agent == "Evidence" ? """{"tool":"done"}""" : null);

        var (dispute, _) = await OpenAsync("T100", "I was charged twice.", model);

        Assert.Equal(Outcome.ManualReview, dispute.Recommendation.Policy.Outcome);
    }

    [Fact]
    public async Task EvidenceAgentThatNeverStops_IsCutOff()
    {
        var calls = 0;
        var model = new ScriptedModel(r =>
        {
            if (r.Agent != "Evidence") return null;
            calls++;
            return """{"tool":"check_delivery"}""";
        });

        await OpenAsync("T100", "I was charged twice.", model);

        Assert.Equal(6, calls);
    }

    [Fact]
    public async Task ModelOutage_StillOpensACaseForAPerson()
    {
        var model = new ScriptedModel(_ => throw new ModelException("The service is down."));

        var (dispute, _) = await OpenAsync("T100", "I was charged twice.", model);

        Assert.Equal(DisputeCategory.Unknown, dispute.Category);
        Assert.Equal(Outcome.ManualReview, dispute.Recommendation.Policy.Outcome);
    }

    [Fact]
    public async Task MalformedReply_IsRetriedOnce()
    {
        var first = true;
        var model = new ScriptedModel(r =>
        {
            if (r.Agent != "Intake" || !first) return null;
            first = false;
            return "Sure! Here is your answer";
        });

        var (dispute, _) = await OpenAsync("T100", "I was charged twice.", model);

        Assert.Equal(DisputeCategory.DuplicateCharge, dispute.Category);
        Assert.True(dispute.Audit.Any(a => a.Action == "Reply rejected"));
    }

    [Fact]
    public void LargeAmount_IsNeverRecommendedForRefund()
    {
        var charge = new Transaction("X", "maya", "Skyline Travel", 500.01m, Now, EntryMode.Online);
        var evidence = new Evidence { AlreadyRefunded = false, EarlierPurchasesAtMerchant = 0 };

        var atLimit = DisputePolicy.Evaluate(DisputeCategory.Unauthorized, charge with { Amount = 500m }, evidence, Now);
        var above = DisputePolicy.Evaluate(DisputeCategory.Unauthorized, charge, evidence, Now);

        Assert.Equal(Outcome.Refund, atLimit.Outcome);
        Assert.Equal("R7", above.RuleId);
    }

    [Fact]
    public async Task OpenAiCompatibleModel_ReadsTextAndTokens()
    {
        var model = new OpenAiCompatibleModel(Http(HttpStatusCode.OK,
            """{"choices":[{"message":{"content":"{}"}}],"usage":{"total_tokens":42}}"""), "test-model");

        var reply = await model.CompleteAsync(new ChatRequest("Intake", "Sort this.", "{}"), default);

        Assert.Equal("{}", reply.Text);
        Assert.Equal(42, reply.Tokens);
    }

    [Fact]
    public async Task OpenAiCompatibleModel_TurnsServerErrorsIntoModelException()
    {
        var model = new OpenAiCompatibleModel(Http(HttpStatusCode.TooManyRequests, "{}"), "test-model");

        await Assert.ThrowsAsync<ModelException>(() => model.CompleteAsync(new ChatRequest("Intake", "Sort this.", "{}"), default));
    }

    private static HttpClient Http(HttpStatusCode status, string body) =>
        new(new StubHandler(status, body)) { BaseAddress = new Uri("https://model.test/v1/") };

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    /// <summary>Returns a scripted reply, or falls back to the simulated model when the script gives null.</summary>
    private sealed class ScriptedModel(Func<ChatRequest, string?> script) : IChatModel
    {
        private readonly SimulatedModel _fallback = new();
        public string Name => "scripted";

        public Task<ChatReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken) =>
            script(request) is { } text ? Task.FromResult(new ChatReply(text, 0)) : _fallback.CompleteAsync(request, cancellationToken);
    }
}
