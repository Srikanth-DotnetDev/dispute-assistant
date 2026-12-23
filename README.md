# Dispute Assistant

AI agents investigate a disputed card charge and explain what they found. Plain C# rules decide what to recommend, and only a person can approve a refund.

![CI](https://github.com/Srikanth-DotnetDev/dispute-assistant/actions/workflows/ci.yml/badge.svg)

![The dispute desk, showing a recommended refund and the steps behind it](docs/screenshot.png)

## How it works

```mermaid
flowchart LR
    M[Customer message] --> I[Intake agent]
    I --> E[Evidence agent]
    E <--> L[(Ledger tools)]
    E --> P{{Policy rules in C#}}
    P --> R[Reviewer agent]
    R --> H[Person decides]
    H --> F[Refund or denial]
```

| Step | Job | What limits it |
|---|---|---|
| **Intake agent** | Sorts the customer's words into a dispute type | Must pick from a fixed list, or the case is marked unclear |
| **Evidence agent** | Chooses which records to look up | Four read-only tools, tied to this customer and charge, with a step limit |
| **Policy** | Decides refund, deny or manual review | Ordinary code with numbered rules |
| **Reviewer agent** | Explains the result to the employee | Its draft is dropped if it changes the outcome, the rule or the amount |
| **Person** | Makes the decision | Must give a name and a reason |

## Design decisions

- **Models never move money.** The refund amount comes from the ledger, and a charge can be refunded only once.
- **Customer text is untrusted.** It is passed as JSON data. A message that talks an agent into something can at worst change the dispute type, and a person still decides.
- **Failure leads to a person.** If the model is down, replies with nonsense or skips a lookup, the case goes to manual review.
- **Every step is recorded.** The audit log shows each reply, lookup, rule and decision.

## Results

20 labelled cases run on every push. The build fails if any case wrongly suggests a refund.

| Model | Type correct | Recommendation correct | Wrongly suggested refunds |
|---|---|---|---|
| Simulated (keywords) | 17/20 | 17/20 | 0 |

The simulated model only matches keywords, so this is a baseline for the workflow, not a measure of AI quality. Its three misses are customers who describe the problem in unusual words.

## Run it

You need the .NET 10 SDK. No AI key is needed.

```bash
dotnet run --project src/DisputeAssistant.Api        # then open http://localhost:5080
dotnet test
dotnet run --project evals/DisputeAssistant.Evals
```

To use a real model, point the app at any service with an OpenAI-style chat completions API:

```bash
export Model__Endpoint=https://your-service/v1
export Model__Name=your-model
export Model__ApiKey=your-key
```

The scored cases use `MODEL_ENDPOINT`, `MODEL_NAME` and `MODEL_API_KEY`.

## Current limits

- All customers, charges and rules are invented.
- There is no sign-in, so the name on a decision is not verified.
- Cases are held in memory and reset on restart.
- Evidence is gathered when a case opens and is not refreshed before the decision.
- It has not been scored with a real model yet.
