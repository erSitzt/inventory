using Inventory.Data.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Inventory.Server.Chat;

public static class ChatSetup
{
    /// <summary>
    /// Nur wenn der Chat in der Konfiguration eingeschaltet ist; sonst gibt es seine Dienste gar nicht, und jede Stelle der
    /// Oberfläche, die ihn zeigen würde, fragt <see cref="InventoryOptions.Chat"/> ab.
    /// </summary>
    public static void AddInventoryChat(this IServiceCollection services, InventoryOptions options)
    {
        if (!options.Chat.Enabled)
            return;
        services.AddSingleton<ChatTokenStore>();
        services.AddSingleton<ChatSettingsStore>();
        services.AddSingleton<ChatHistoryService>();
        services.TryAddSingleton<IChatClientFactory, OpenAiChatClientFactory>();
        services.TryAddSingleton<IMcpConnection, LoopbackMcpConnection>();
        services.AddSingleton<ChatService>();
    }
}
