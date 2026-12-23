using System.Net.Http.Json;
using System.Text.Json;

namespace DisputeAssistant.Core.Models;

/// <summary>Calls any service that offers the OpenAI chat completions format, including Azure OpenAI's v1 endpoint.</summary>
public sealed class OpenAiCompatibleModel(HttpClient http, string model) : IChatModel
{
    public string Name => model;

    public async Task<ChatReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        var body = new
        {
            model,
            messages = new object[]
            {
                new { role = "system", content = request.Instructions },
                new { role = "user", content = request.Input }
            },
            response_format = new { type = "json_object" }
        };

        try
        {
            using var response = await http.PostAsJsonAsync("chat/completions", body, cancellationToken);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var text = json.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            var tokens = json.TryGetProperty("usage", out var usage) ? usage.GetProperty("total_tokens").GetInt32() : 0;
            return new ChatReply(text ?? "", tokens);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException
            or InvalidOperationException or IndexOutOfRangeException
            || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new ModelException("The AI model did not give a usable reply.", ex);
        }
    }
}
