using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace Echokraut.Services.SelfTest.E2e.Stages;

/// <summary>
/// Part <c>list-click</c>: the Characters list searched down to 0 rows and then to the ten seeded NPCs 010-019, then a real
/// mouse click on the second row. Only the game's own hit test can open that row's page, so a collision node list left
/// from before the filter fails here. The list seed stays for <c>search</c>.
/// </summary>
public sealed partial class UiStage
{
    internal const string ListClickPartId = "list-click";
    private const int FilteredRows = 10;

    private static readonly string[] SeededNames = Enumerable.Range(1, E2eListSeed.Characters).Select(E2eListSeed.CharacterName).ToArray();

    private static TimeSpan ListClickBudget => TimeSpan.FromMinutes(1);

    private async Task<SelfTestResult> ListClickAsync(E2eContext ctx, CancellationToken ct)
    {
        if (!_platform.IsWindows) return SelfTestResult.Skip($"Mouse input is only wired for Windows, this host is {_platform.Host}.");
        if (_mouse == null) return SelfTestResult.Skip("No mouse wired.");
        if (_seed == null) return SelfTestResult.Skip("No list seed wired.");
        if (_voiceKey() is not { Length: > 0 } voice) return SelfTestResult.Fail("no enabled voice for the seeded characters.");
        await EnsureSeededAsync(ctx, voice).ConfigureAwait(false);
        const string config = OwnedWindowIds.Config;
        if (await _ui.OpenAsync(config, ct).ConfigureAwait(false) is { } openError) return SelfTestResult.Fail(openError);
        try
        {
            if (await _ui.StepAsync(config, CharactersTab, ct).ConfigureAwait(false) is { } tabError)
                return SelfTestResult.Fail($"{CharactersTab}: {tabError}");
            foreach (var (term, rows) in new[] { (NoMatch, 0), (CharactersTerm, FilteredRows) })
                if (await FilterProblemAsync(term, rows, ct).ConfigureAwait(false) is { } problem)
                    return SelfTestResult.Fail(problem);
            return await ClickSecondRowAsync(_mouse, ct).ConfigureAwait(false);
        }
        finally
        {
            await _ui.CloseAsync(config, ct).ConfigureAwait(false);
        }
    }

    private async Task<string?> FilterProblemAsync(string term, int rows, CancellationToken ct)
    {
        var (total, error) = await TypeAndCountAsync(OwnedWindowIds.Config, CharactersSearch, CharactersList, term, rows, ct).ConfigureAwait(false);
        if (error != null) return error;
        return total == rows
            ? null
            : $"Characters search '{term}' counts {total?.ToString(CultureInfo.InvariantCulture) ?? "?"} rows instead of {rows.ToString(CultureInfo.InvariantCulture)}.";
    }

    private async Task<SelfTestResult> ClickSecondRowAsync(IE2eMouse mouse, CancellationToken ct)
    {
        const string config = OwnedWindowIds.Config;
        var state = await SettledStateAsync(config, s => DrawnSeedRows(s).Length == FilteredRows).ConfigureAwait(false);
        var rows = state == null ? [] : DrawnSeedRows(state);
        if (state == null || rows.Length < 2)
            return SelfTestResult.Fail($"the filtered Characters list draws {rows.Length} of its {FilteredRows} rows, no second one to click.");

        var name = rows[1].Text;
        var rect = rows[1].Rect;
        var centre = new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        if ((await mouse.ClickAsync(config, centre, state.Screen, ct).ConfigureAwait(false)).Problem is { } blocked)
            return SelfTestResult.Fail($"no click on row 2 ({name}): {blocked}.");

        var opened = OpenedSeedPage(await SettledStateAsync(config, s => OpenedSeedPage(s) != null).ConfigureAwait(false));
        return opened == name
            ? SelfTestResult.Pass($"After 0 and then {FilteredRows} rows a mouse click on row 2 opened {name}'s page.")
            : SelfTestResult.Fail($"the click on row 2 ({name}) opened {(opened == null ? "no page" : $"{opened}'s page")}.");
    }

    /// <summary>The seeded names the list draws, top to bottom; the search field's text is no full name.</summary>
    private static OwnedWindowText[] DrawnSeedRows(OwnedWindowState state) =>
        state.Texts.Where(t => t.InClip && SeededNames.Contains(t.Text)).OrderBy(t => t.ScreenY).ToArray();

    private static string? OpenedSeedPage(OwnedWindowState? state) => SeededNames.FirstOrDefault(n => ShowsPageOf(state, n));
}
