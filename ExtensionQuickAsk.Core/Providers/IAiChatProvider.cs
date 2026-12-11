using ExtensionQuickAsk.Core.Models;

namespace ExtensionQuickAsk.Core.Providers;

public interface IAiChatProvider
{
    AiProviderType ProviderType { get; }

    IAsyncEnumerable<AiStreamChunk> StreamChatAsync(
        AiChatRequest request,
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken);

    Task<ConnectionTestResult> TestConnectionAsync(
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken,
        string? overrideModel = null);

    Task<ModelFetchResult> FetchModelsAsync(
        ProviderConfig config,
        string apiKey,
        GlobalChatSettings globalSettings,
        CancellationToken cancellationToken);
}

public sealed class AiProviderException : Exception
{
    public AiProviderException(string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }

    public int? StatusCode { get; }
}
