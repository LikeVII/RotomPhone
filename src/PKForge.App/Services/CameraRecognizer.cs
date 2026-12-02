using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace PKForge.App.Services;

/// <summary>What the camera thinks it sees: the Pokédex number, how sure it is and how far ahead of the second guess.</summary>
public sealed record Recognition(int Species, float Probability, float Margin);

/// <summary>
/// Recognises any of the 1025 Pokémon from a picture, on the phone, with no internet once the model is downloaded.
/// Model: skshmjn/Pokemon-classifier-gen9-1025 (Apache-2.0, a ViT fine-tuned on Pokémon art), converted to ONNX int8 by the "Camera model" workflow.
/// </summary>
public sealed class CameraRecognizer
{
    private const string ModelUrl = "https://github.com/LikeVII/RotomPhone/releases/download/camera-model/model.onnx";
    private const int Size = 224;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private InferenceSession? _session;

    private static string ModelPath => Path.Combine(FileSystem.AppDataDirectory, "camera", "model.onnx");

    /// <summary>Why the last recognition failed, for the screen.</summary>
    public string? RecogniseError { get; private set; }

    public bool IsDownloaded => File.Exists(ModelPath);

    /// <summary>Why the last download failed, for the screen.</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Downloads the model once (about 88 MB), reporting progress from 0 to 1. It keeps what it already has and
    /// carries on from there, so a dropped connection or a closed screen never restarts it from zero.
    /// </summary>
    public async Task<bool> EnsureModelAsync(IProgress<double> progress, CancellationToken cancel)
    {
        if (IsDownloaded) return true;
        Directory.CreateDirectory(Path.GetDirectoryName(ModelPath)!);
        var temporary = ModelPath + ".part";
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            try
            {
                var have = File.Exists(temporary) ? new FileInfo(temporary).Length : 0L;
                using var request = new HttpRequestMessage(HttpMethod.Get, ModelUrl);
                if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
                if (response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    // Everything was already downloaded.
                    File.Move(temporary, ModelPath, true);
                    return true;
                }
                response.EnsureSuccessStatusCode();
                var resumed = response.StatusCode == System.Net.HttpStatusCode.PartialContent;
                if (!resumed) have = 0;
                var total = have + (response.Content.Headers.ContentLength ?? 88_000_000L);
                await using (var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
                await using (var target = new FileStream(temporary, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write))
                {
                    var buffer = new byte[81920];
                    var done = have;
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                        done += read;
                        progress.Report(Math.Min(1.0, (double)done / total));
                    }
                }
                File.Move(temporary, ModelPath, true);
                LastError = null;
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error)
            {
                LastError = $"{error.GetType().Name}: {error.Message}";
                AppLog.Warn("camera", $"Model download attempt {attempt} failed: {error.Message}");
                await Task.Delay(1500 * attempt, cancel).ConfigureAwait(false);
            }
        }
        return false;
    }

    /// <summary>Looks at a JPEG picture (the middle square of it) and returns the best guess.</summary>
    public Recognition? Recognise(Stream picture)
    {
        try
        {
            using var bitmap = Decode(picture);
            if (bitmap is null) return null;
            var side = Math.Min(bitmap.Width, bitmap.Height);
            var source = new SKRect((bitmap.Width - side) / 2f, (bitmap.Height - side) / 2f, (bitmap.Width + side) / 2f, (bitmap.Height + side) / 2f);
            using var small = new SKBitmap(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(small))
            {
                using var image = SKImage.FromBitmap(bitmap);
                canvas.DrawImage(image, source, new SKRect(0, 0, Size, Size), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }
            var pixels = small.Pixels;
            // An empty, dark or flat picture (lens covered, blank wall) has nothing to recognise: do not even run the model.
            double sumLuma = 0, sumSquares = 0;
            foreach (var color in pixels)
            {
                var luma = 0.299 * color.Red + 0.587 * color.Green + 0.114 * color.Blue;
                sumLuma += luma;
                sumSquares += luma * luma;
            }
            var mean = sumLuma / pixels.Length;
            var deviation = Math.Sqrt(Math.Max(0, sumSquares / pixels.Length - mean * mean));
            if (mean < 18 || deviation < 9) return new Recognition(0, 0, 0);
            _session ??= new InferenceSession(ModelPath);
            var tensor = new DenseTensor<float>([1, 3, Size, Size]);
            for (var y = 0; y < Size; y++)
                for (var x = 0; x < Size; x++)
                {
                    var color = pixels[y * Size + x];
                    tensor[0, 0, y, x] = (color.Red / 255f - 0.5f) / 0.5f;
                    tensor[0, 1, y, x] = (color.Green / 255f - 0.5f) / 0.5f;
                    tensor[0, 2, y, x] = (color.Blue / 255f - 0.5f) / 0.5f;
                }
            using var results = _session.Run([NamedOnnxValue.CreateFromTensor("pixel_values", tensor)]);
            var logits = results.First().AsEnumerable<float>().ToArray();
            if (logits.Length < 2) return null;
            int best = 0, second = -1;
            for (var i = 1; i < logits.Length; i++)
            {
                if (logits[i] > logits[best]) { second = best; best = i; }
                else if (second < 0 || logits[i] > logits[second]) second = i;
            }
            var maximum = logits[best];
            double sum = 0;
            foreach (var value in logits) sum += Math.Exp(value - maximum);
            return new Recognition(best + 1, (float)(1.0 / sum), maximum - logits[second]);
        }
        catch (Exception error)
        {
            AppLog.Warn("camera", $"Recognition failed: {error.Message}");
            RecogniseError = Describe(error);
            return null;
        }
    }

    /// <summary>The whole chain of errors, and whether the engine's native library is in the app, to find out what went wrong.</summary>
    private static string Describe(Exception error)
    {
        var text = new System.Text.StringBuilder();
        for (var e = error; e is not null; e = e.InnerException)
            text.Append(e.GetType().Name).Append(": ").Append(e.Message).Append(" | ");
        try
        {
            var folder = Android.App.Application.Context.ApplicationInfo?.NativeLibraryDir;
            if (folder is not null && Directory.Exists(folder))
                text.Append("native libs: ").Append(string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName)));
            else text.Append("native folder: ").Append(folder ?? "?");
        }
        catch (Exception inner)
        {
            text.Append("native check failed: ").Append(inner.Message);
        }
        return text.ToString();
    }

    // Every error in the chain, plus the native libraries the app was installed with (to see whether the engine is there).
    private static string Describe(Exception error)
    {
        var text = new System.Text.StringBuilder();
        for (Exception? e = error; e is not null; e = e.InnerException)
            text.Append(e.GetType().Name).Append(": ").Append(e.Message).Append(" | ");
        try
        {
            var folder = Android.App.Application.Context.ApplicationInfo?.NativeLibraryDir;
            text.Append("libs=").Append(folder is not null && Directory.Exists(folder) ? string.Join(",", Directory.GetFiles(folder).Select(Path.GetFileName)) : "none");
        }
        catch (Exception inner)
        {
            text.Append("libs? ").Append(inner.Message);
        }
        return text.ToString();
    }

    // Phone pictures are often stored sideways with a note saying how to turn them: do it.
    private static SKBitmap? Decode(Stream picture)
    {
        using var memory = new MemoryStream();
        picture.CopyTo(memory);
        var bytes = memory.ToArray();
        using var codec = SKCodec.Create(new MemoryStream(bytes));
        var origin = codec?.EncodedOrigin ?? SKEncodedOrigin.TopLeft;
        var decoded = SKBitmap.Decode(bytes);
        if (decoded is null) return null;
        var degrees = origin switch
        {
            SKEncodedOrigin.RightTop => 90,
            SKEncodedOrigin.BottomRight => 180,
            SKEncodedOrigin.LeftBottom => 270,
            _ => 0,
        };
        if (degrees == 0) return decoded;
        var swap = degrees != 180;
        var turned = new SKBitmap(swap ? decoded.Height : decoded.Width, swap ? decoded.Width : decoded.Height);
        using (var canvas = new SKCanvas(turned))
        {
            canvas.Translate(turned.Width / 2f, turned.Height / 2f);
            canvas.RotateDegrees(degrees);
            canvas.Translate(-decoded.Width / 2f, -decoded.Height / 2f);
            canvas.DrawBitmap(decoded, 0, 0);
        }
        decoded.Dispose();
        return turned;
    }
}
