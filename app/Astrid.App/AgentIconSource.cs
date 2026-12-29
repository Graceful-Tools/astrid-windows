using System.Collections.Concurrent;
using System.Text;
using Astrid.App.ViewModels;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace Astrid.App;

/// <summary>
/// An agent's icon from the server, as a picture (task 72241d08). Each is fetched once a run. The
/// picture is handed out empty and filled when it arrives, so a face shows its initials until then,
/// and for good when it does not.
/// </summary>
internal static class AgentIconSource
{
    private const int Pixels = 96;
    private static readonly HttpClient Http = new();
    private static readonly ConcurrentDictionary<Uri, Task<string>> Art = new();

    internal static ImageSource For(Uri address)
    {
        var source = new SvgImageSource { RasterizePixelWidth = Pixels, RasterizePixelHeight = Pixels };
        _ = FillAsync(source, address);
        return source;
    }

    private static async Task FillAsync(SvgImageSource source, Uri address)
    {
        try
        {
            var svg = RemotePicture.OnWhite(await Art.GetOrAdd(address, static uri => Http.GetStringAsync(uri)));
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(Encoding.UTF8.GetBytes(svg));
                await writer.StoreAsync();
                await writer.FlushAsync();
            }
            stream.Seek(0);
            await source.SetSourceAsync(stream);
        }
        catch (Exception)
        {
            // No connection, or not a picture. The next face to ask tries again.
            Art.TryRemove(address, out _);
        }
    }
}
