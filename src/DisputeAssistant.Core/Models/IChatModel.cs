namespace DisputeAssistant.Core.Models;

/// <param name="Agent">Which agent is asking. Used for logging and by the simulated model.</param>
/// <param name="Instructions">Trusted text written by us.</param>
/// <param name="Input">JSON data. It may contain customer text, so it is never trusted as instructions.</param>
public sealed record ChatRequest(string Agent, string Instructions, string Input);

public sealed record ChatReply(string Text, int Tokens);

/// <summary>The one place the app talks to an AI model, so the provider can be swapped.</summary>
public interface IChatModel
{
    string Name { get; }
    Task<ChatReply> CompleteAsync(ChatRequest request, CancellationToken cancellationToken);
}

/// <summary>The model could not be reached or gave an unusable reply.</summary>
public sealed class ModelException(string message, Exception? inner = null) : Exception(message, inner);
