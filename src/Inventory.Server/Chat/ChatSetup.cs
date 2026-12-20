using Inventory.Data.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Inventory.Server.Chat;

public static class ChatSetup
{
    /// <summary>
    /// Die Dienste gibt es immer; ob der Chat zu sehen ist und Tokens gelten, entscheidet <see cref="ChatSwitch"/>, den jede
    /// Stelle der Oberfläche und der MCP-Server abfragt.
    /// </summary>
    public static void AddInventoryChat(this IServiceCollection services)
    {
        services.AddSingleton<ChatSwitch>();
        services.AddSingleton<ChatTokenStore>();
        services.AddSingleton<ChatSettingsStore>();
        services.AddSingleton<ChatHistoryService>();
        services.TryAddSingleton<IChatClientFactory, OpenAiChatClientFactory>();
        services.TryAddSingleton<IMcpConnection, LoopbackMcpConnection>();
        services.AddSingleton<ChatService>();
    }
}
