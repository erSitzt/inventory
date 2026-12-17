using System.ClientModel;
using Microsoft.Extensions.AI;
using OpenAI;

namespace Inventory.Server.Chat;

/// <summary>Baut den Client zum KI-Endpunkt; in Tests ersetzt durch einen, der festgelegte Antworten gibt.</summary>
public interface IChatClientFactory
{
    IChatClient Create(ChatEndpoint endpoint);
}

/// <summary>
/// OpenAI-kompatible Endpunkte (Chat Completions mit Function Calling): OpenAI, Azure OpenAI (v1), Ollama, LM Studio, vLLM,
/// LiteLLM, OpenRouter, Mistral und andere. Lokale Server ohne Schlüssel bekommen einen Platzhalter, weil das SDK einen verlangt.
/// </summary>
public sealed class OpenAiChatClientFactory : IChatClientFactory
{
    /// <summary>Lokale Modelle brauchen für eine Antwort mit vielen Werkzeugen gut eine Minute; länger wartet niemand.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    public IChatClient Create(ChatEndpoint endpoint)
    {
        var options = new OpenAIClientOptions { Endpoint = endpoint.Url, NetworkTimeout = Timeout };
        var credential = new ApiKeyCredential(string.IsNullOrEmpty(endpoint.ApiKey) ? "none" : endpoint.ApiKey);
        return new OpenAI.Chat.ChatClient(endpoint.Model, credential, options).AsIChatClient();
    }
}
