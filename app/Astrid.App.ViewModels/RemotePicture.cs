using System.Text.RegularExpressions;

namespace Astrid.App.ViewModels;

/// <summary>
/// Where a person's or an agent's picture is drawn from (task 72241d08). The server sends an agent's
/// icon as a path on itself (<c>/api/v1/agent-icon/claude</c>), and it is an SVG.
/// </summary>
public static partial class RemotePicture
{
    private const string AgentIconPath = "/api/v1/agent-icon/";

    /// <summary>The picture's address, with a path resolved on <paramref name="origin"/>; null for none.</summary>
    public static Uri? Address(string? address, string origin)
    {
        if (string.IsNullOrWhiteSpace(address) || address.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }
        var whole = address[0] == '/' ? origin.TrimEnd('/') + address : address;
        return Uri.TryCreate(whole, UriKind.Absolute, out var uri) ? uri : null;
    }

    /// <summary>Whether this is one of the server's own agent icons, the only SVG this app loads.</summary>
    public static bool IsAgentIcon(Uri address, string origin) =>
        address.AbsoluteUri.StartsWith(origin.TrimEnd('/') + AgentIconPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The icon with a white ground. The marks have none, and a face draws its initials under the
    /// picture, which would show through.
    /// </summary>
    public static string OnWhite(string svg)
    {
        var root = Root().Match(svg);
        if (!root.Success)
        {
            return svg;
        }
        var box = root.Groups["box"].Value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        return box.Length != 4
            ? svg
            : svg.Insert(root.Index + root.Length,
                $"<rect x=\"{box[0]}\" y=\"{box[1]}\" width=\"{box[2]}\" height=\"{box[3]}\" fill=\"#FFFFFF\"/>");
    }

    [GeneratedRegex("<svg\\b[^>]*\\bviewBox=\"(?<box>[-\\d., ]+)\"[^>]*>")]
    private static partial Regex Root();
}
