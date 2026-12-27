using Allegiance.ClientCore.MonoGame.Rendering;

namespace Allegiance.ClientCore.MonoGame;

/// <summary>TM2 — the size of the memory for detailed textures: automatic from the card, or the player's own.</summary>
public sealed partial class Game1
{
    private readonly string? _textureMemoryAsked = Environment.GetEnvironmentVariable(HdMaterialRenderer.BudgetEnvVar);
    private long? _cardMemory;

    private long ReadTextureMemory()
    {
        _cardMemory = TextureMemory.OfCard();
        long bytes = TextureMemory.BytesFor(_textureMemoryAsked, _upscaling.TextureMemoryMib, _cardMemory);
        Console.WriteLine($"[hd] graphics card memory: {(_cardMemory is { } card ? $"{card >> 20} MiB" : "unknown")}; texture memory {bytes >> 20} MiB"
            + (string.IsNullOrWhiteSpace(_textureMemoryAsked) ? _upscaling.TextureMemoryMib == 0 ? " (automatic)" : " (chosen)" : " (environment)"));
        return bytes;
    }

    /// <summary>The settings row: at once, also in a match, whose ships then load again as large as they fit.</summary>
    private void StepTextureMemory(int direction)
    {
        _upscaling.TextureMemoryMib = TextureMemory.Step(_upscaling.TextureMemoryMib, direction);
        _hdMaterials.BudgetBytes = TextureMemory.BytesFor(_textureMemoryAsked, _upscaling.TextureMemoryMib, _cardMemory);
        _hdPrewarmFor = null;
    }
}
