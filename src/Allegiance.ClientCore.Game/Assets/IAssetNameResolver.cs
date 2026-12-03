namespace Allegiance.ClientCore.MonoGame.Assets;

/// <summary>
/// P1122 — a source that can name the spelling it would open for a relative path.
/// <see cref="IAssetSource.Exists"/> answers case-blindly on sources that resolve a
/// different casing (native ran on Windows), so a caller that needs the artwork's
/// real relative name (e.g. <c>BtnQuitbmp.mdl</c> for a request of
/// <c>btnquitbmp.mdl</c>) asks this instead of assuming the request is the name.
/// Optional: sources without it behave exactly as before.
/// </summary>
public interface IAssetNameResolver
{
    /// <summary>The source's spelling of the file <paramref name="relativePath"/>
    /// resolves to (the request itself when that exact file exists), or null when
    /// it resolves to no file.</summary>
    string? ResolveName(string relativePath);
}
