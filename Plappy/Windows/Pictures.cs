using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace Plappy.Windows;

/// <summary>
/// The library's preview pictures: PNG and JPEG files in Plappy's own folder, imported ones copied in, shown small. Pictures load two at a
/// time and only for tiles drawn (<see cref="TileCache{T}"/>).
/// </summary>
internal sealed class Pictures : IDisposable
{
    public const int Edge = 512;
    private const long MaxFile = 64L * 1024 * 1024;

    private readonly string folder;
    private readonly ITextureProvider textures;
    private readonly TileCache<IDalamudTextureWrap> tiles;
    private bool disposed;

    public Pictures(string folder, ITextureProvider textures)
    {
        this.folder = folder;
        this.textures = textures;
        tiles = new TileCache<IDalamudTextureWrap>((path, _) => Read(path), 2, 160, 120);
    }

    /// <summary>The picture of that name, or null while it loads or when it is gone.</summary>
    public IDalamudTextureWrap? Get(string name) => disposed ? null : tiles.Get(PathOf(name), false, ImGui.GetFrameCount());

    public string PathOf(string name) => Path.Combine(folder, Path.GetFileName(name));

    /// <summary>A new file's name for a picture.</summary>
    public string NewName(string extension)
    {
        Directory.CreateDirectory(folder);
        return Guid.NewGuid().ToString("N")[..12] + extension;
    }

    /// <summary>Copies a picture in; its name here, or why not.</summary>
    public (string? Name, string? Problem) Import(string file)
    {
        try
        {
            var extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension is not (".png" or ".jpg" or ".jpeg"))
                return (null, "Pick a PNG or JPEG picture.");
            if (new FileInfo(file).Length > MaxFile)
                return (null, "That picture is too large.");
            var name = NewName(extension);
            File.Copy(file, PathOf(name));
            return (name, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, $"The picture couldn't be copied: {e.Message}");
        }
    }

    /// <summary>Deletes a picture Plappy made or copied in.</summary>
    public void Delete(string name)
    {
        tiles.Forget(PathOf(name));
        try { File.Delete(PathOf(name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private async Task<IDalamudTextureWrap?> Read(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).Length > MaxFile)
            return null;
        var full = await textures.CreateFromImageAsync(await File.ReadAllBytesAsync(path).ConfigureAwait(false), "Plappy").ConfigureAwait(false);
        var scale = (float)Edge / Math.Max(full.Width, full.Height);
        if (scale >= 1)
            return full;
        using (full)
            return await textures.CreateFromExistingTextureAsync(full,
                new TextureModificationArgs { NewWidth = Math.Max(1, (int)(full.Width * scale)), NewHeight = Math.Max(1, (int)(full.Height * scale)) }, true, "Plappy").ConfigureAwait(false);
    }

    public void Dispose()
    {
        disposed = true;
        tiles.Clear();
    }
}
