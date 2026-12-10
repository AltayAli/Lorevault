using Lorevault.Tests.Support;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using OllamaSharp;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class AiClientRegistrationTests(LorevaultApiFactory factory)
{
    [Fact]
    public void Chat_client_targets_the_configured_chat_model()
    {
        var chat = factory.Services.GetRequiredService<IChatClient>();

        chat.GetService<OllamaApiClient>()!.SelectedModel.Should().Be(LorevaultApiFactory.ChatModel);
    }

    [Fact]
    public void Embedding_generator_targets_the_configured_embedding_model()
    {
        var embeddings = factory.Services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();

        embeddings.GetService<OllamaApiClient>()!.SelectedModel.Should().Be(LorevaultApiFactory.EmbeddingModel);
    }
}
