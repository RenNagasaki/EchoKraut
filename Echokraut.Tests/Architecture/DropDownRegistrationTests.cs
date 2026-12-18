using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Echokraut.Tests.Architecture;

/// <summary>
/// Every dropdown the UI layer constructs must be registered in <c>Echotools.UI.DropDownRegistry</c> in the same
/// method, or an open one can never be found and collapsed (plan 2026-12-13-dropdown-collapse-on-hide).
/// </summary>
public class DropDownRegistrationTests
{
    // Bump together with a new dropdown (and its Register call, sweep case and probe minimum).
    private const int ExpectedSites = 15;

    private static readonly Regex Construction = new(@"new\s+(StringDropDownNode|EnumDropDownNode\s*<|DropDownNode\s*<)", RegexOptions.Compiled);
    private static readonly Regex MemberDeclaration = new(
        @"^\s*(?:(?:public|private|internal|protected)\s+)(?:(?:static|override|async|unsafe|sealed|virtual|new|partial|readonly)\s+)*[\w<>\[\],.?]+\s+\w+\s*(?:<[^>]*>)?\s*\(",
        RegexOptions.Compiled);

    private sealed record Site(string File, int Line, int MemberStart);

    [Fact]
    public void EveryDropDownConstruction_IsRegisteredInTheSameMethod()
    {
        var sites = new List<Site>();
        var unregistered = new List<string>();
        foreach (var file in Directory.EnumerateFiles(WindowsFolder(), "*.cs", SearchOption.AllDirectories).Order())
        {
            var lines = File.ReadAllLines(file);
            var fileSites = new List<Site>();
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("//") || !Construction.IsMatch(lines[i])) continue;
                fileSites.Add(new Site(Path.GetRelativePath(RepoRoot(), file), i + 1, MemberStartOf(lines, i)));
            }
            sites.AddRange(fileSites);
            foreach (var member in fileSites.GroupBy(s => s.MemberStart))
            {
                var registers = Regex.Matches(MemberBody(lines, member.Key), @"\bRegister\s*\(").Count;
                if (member.Key < 0 || registers < member.Count())
                    unregistered.AddRange(member.Select(s => $"{s.File}:{s.Line}"));
            }
        }

        Assert.True(unregistered.Count == 0, "dropdown constructed without a Register( in the same method: " + string.Join(", ", unregistered));
        Assert.True(sites.Count == ExpectedSites,
            $"expected {ExpectedSites} dropdown construction sites, found {sites.Count}: " + string.Join(", ", sites.Select(s => $"{s.File}:{s.Line}")));
    }

    /// <summary>The line of the nearest member declaration above <paramref name="line"/>; local functions carry no access modifier.</summary>
    private static int MemberStartOf(string[] lines, int line)
    {
        for (var i = line; i >= 0; i--)
            if (MemberDeclaration.IsMatch(lines[i])) return i;
        return -1;
    }

    /// <summary>From the declaration's first '{' to its matching '}'; empty for an expression-bodied member.</summary>
    private static string MemberBody(string[] lines, int start)
    {
        if (start < 0) return "";
        var text = string.Join("\n", lines.Skip(start));
        var open = text.IndexOf('{');
        var arrow = text.IndexOf("=>", System.StringComparison.Ordinal);
        if (open < 0 || (arrow >= 0 && arrow < open && text.IndexOf(';') < open)) return "";
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[open..(i + 1)];
        }
        return text[open..];
    }

    private static string WindowsFolder() => Path.Combine(RepoRoot(), "Echokraut", "Windows");

    private static string RepoRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));
}
