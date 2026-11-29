using GrimPlanner.Core.Cache;
using Godot;

namespace GrimPlanner.App.Viewer;

/// <summary>
/// Renders small pictures of models, one at a time, in a hidden viewport, and keeps them on disk.
/// Requests carry a generation number: when the result list changes, older requests are dropped.
/// </summary>
public partial class ThumbnailRenderer : Node
{
    private readonly Queue<(string Path, int Generation, Action<Texture2D> Done)> _queue = new();
    private SubViewport _viewport = null!;
    private StudioScene _scene = null!;
    private ThumbnailCache _cache = null!;
    private bool _busy;
    private int _generation;

    public int Size { get; set; } = 160;
    public int TriangleLimit { get; set; } = 40_000;
    public long MaxFileBytes { get; set; } = 300L << 20;

    public void Configure(ThumbnailCache cache, int size, int triangleLimit, long maxFileBytes)
    {
        _cache = cache;
        Size = size;
        TriangleLimit = triangleLimit;
        MaxFileBytes = maxFileBytes;
        if (_viewport is not null)
        {
            _viewport.Size = new Vector2I(size, size);
        }
    }

    public override void _Ready()
    {
        _viewport = new SubViewport
        {
            Size = new Vector2I(Size, Size),
            OwnWorld3D = true,
            Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        AddChild(_viewport);
        _scene = new StudioScene();
        _viewport.AddChild(_scene);
    }

    /// <summary>Forget everything queued so far (the visible list changed).</summary>
    public void NewGeneration()
    {
        _generation++;
        _queue.Clear();
    }

    /// <summary>Godot can decode these picture formats.</summary>
    public static bool IsLoadableImage(string path) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp";

    /// <summary>Gets a thumbnail for a picture or an STL file; pictures and cached thumbnails decode off the main thread.</summary>
    public async void Request(string path, Action<Texture2D> done)
    {
        var generation = _generation;
        var fromCache = !IsLoadableImage(path);
        var picture = !fromCache ? path : _cache.TryGet(path, Size, out var cached) ? cached : null;
        if (picture is not null)
        {
            var image = await LoadImageAsync(picture, () => generation == _generation);
            if (generation != _generation || !IsInstanceValid(this))
            {
                return;
            }
            if (image is not null)
            {
                done(ImageTexture.CreateFromImage(image));
                return;
            }
            if (!fromCache)
            {
                return; // a broken picture of a model; the grid falls back to nothing for now
            }
            // a damaged cached thumbnail: drop it and render a new one below
            try
            {
                System.IO.File.Delete(picture);
            }
            catch (System.IO.IOException)
            {
            }
        }
        // a 3MF is a zip: its mesh can be many times the file size. This skips likely-big ones early;
        // the hard cap is the unpacked-bytes limit passed to the reader below.
        var weight = path.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) ? 8 : 1;
        if (!MeshLoader.CanPreview(path) || new System.IO.FileInfo(path) is { Exists: true } info && info.Length * weight > MaxFileBytes)
        {
            return;
        }
        _queue.Enqueue((path, _generation, done));
        if (!_busy)
        {
            RenderNext();
        }
    }

    private async void RenderNext()
    {
        while (_queue.Count > 0)
        {
            var (path, generation, done) = _queue.Dequeue();
            if (generation != _generation)
            {
                continue;
            }
            _busy = true;
            try
            {
                var prepared = await MeshLoader.LoadAsync(path, TriangleLimit, CancellationToken.None, MaxFileBytes);
                if (generation != _generation)
                {
                    continue;
                }
                _scene.Show(prepared);
                _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var image = _viewport.GetTexture().GetImage();
                var target = _cache.PathFor(path, Size);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                image.SavePng(target);
                if (generation == _generation)
                {
                    done(ImageTexture.CreateFromImage(image));
                }
            }
            catch (Exception error)
            {
                GD.PushWarning($"Thumbnail failed for {path}: {error.Message}");
            }
            finally
            {
                _busy = false;
            }
        }
        _scene.Show(null);
    }

    /// <summary>At most two pictures decode at the same time.</summary>
    private static readonly SemaphoreSlim DecodeSlots = new(2);

    /// <summary>
    /// Decodes and shrinks a picture on a worker thread (no textures are made there). Pictures come
    /// from downloaded folders, so the header is checked first: a small file claiming a huge size is
    /// refused before it can eat the memory. Waiting for a decode slot does not hold a thread.
    /// </summary>
    private static async Task<Image?> LoadImageAsync(string path, Func<bool> stillWanted)
    {
        await DecodeSlots.WaitAsync();
        try
        {
            return stillWanted() ? await Task.Run(() => Decode(path)) : null;
        }
        catch (Exception error)
        {
            GD.PushWarning($"Picture failed to load: {path}: {error.Message}");
            return null;
        }
        finally
        {
            DecodeSlots.Release();
        }
    }

    /// <summary>
    /// Decodes with the loader of the format the header check saw. Image.LoadFromFile would pick the
    /// loader by file extension, so a file whose name and content disagree could be read differently
    /// from how it was checked.
    /// </summary>
    private static Image? Decode(string path)
    {
        var bytes = ImageHeader.ReadIfSafe(path, out var format);
        if (bytes is null)
        {
            return null;
        }
        var image = new Image();
        var result = format switch
        {
            ImageFormat.Png => image.LoadPngFromBuffer(bytes),
            ImageFormat.Jpeg => image.LoadJpgFromBuffer(bytes),
            ImageFormat.WebP => image.LoadWebpFromBuffer(bytes),
            ImageFormat.Bmp => image.LoadBmpFromBuffer(bytes),
            _ => Error.FileUnrecognized,
        };
        if (result != Error.Ok || image.IsEmpty())
        {
            return null;
        }
        // render pictures shipped with a model can be several megapixels; keep only what a tile needs
        const int maxSide = 512;
        if (image.GetWidth() > maxSide || image.GetHeight() > maxSide)
        {
            var scale = maxSide / (float)Math.Max(image.GetWidth(), image.GetHeight());
            image.Resize(Math.Max(1, (int)(image.GetWidth() * scale)), Math.Max(1, (int)(image.GetHeight() * scale)), Image.Interpolation.Bilinear);
        }
        return image;
    }
}
