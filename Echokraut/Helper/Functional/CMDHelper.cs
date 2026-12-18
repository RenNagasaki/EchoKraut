using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Echokraut.Helper.Functional;

internal static class CMDHelper
{
    internal static string CleanAnsi(string input)
    {
        return Regex.Replace(input, @"\x1B\[[0-9;]*[mK]", "").Replace(" ", "  ");
    }

    /// <summary>
    /// The plugin always runs inside Windows or Wine, so the Windows shell opens the url on every host: Wine
    /// hands it to winebrowser, which uses the host's browser.
    /// </summary>
    internal static ProcessStartInfo OpenUrlStartInfo(string url) => new(url) { UseShellExecute = true };

    internal static void OpenUrl(string url)
    {
        try
        {
            using var _ = Process.Start(OpenUrlStartInfo(url));
        }
        catch (Win32Exception)
        {
            // No url handler in this prefix: a button click must not take the frame down.
        }
    }
}
