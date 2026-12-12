using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using Echokraut.DataClasses;
using Echokraut.Helper.Functional;
using Echotools.Logging.Enums;
using Echotools.Logging.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Echokraut.Windows;

/// <summary>Reads and changes the game's focus state. Framework thread only.</summary>
public interface IFocusState
{
    FocusStateSnapshot Read(IReadOnlyList<nint> ownAddons);
    void Apply(FocusCleanupPlan plan);
}

/// <summary>
/// Keeps the game's focus state free of disposed nodes of own addons and of own addons that close
/// (plan 2026-12-12-e2e-focus-crash). Pointers are read at event time: popups exist only after their parent made them.
/// </summary>
public sealed class OwnedAddonFocusGuard : IDisposable
{
    private static readonly TimeSpan OffThreadWait = TimeSpan.FromSeconds(2);
    private static readonly IReadOnlySet<nint> NoNodes = new HashSet<nint>();

    private readonly IAddonLifecycle _lifecycle;
    private readonly IFramework _framework;
    private readonly ILogService _log;
    private readonly Func<IEnumerable<nint>> _ownAddons;
    private readonly IFocusState _focusState;

    public OwnedAddonFocusGuard(IAddonLifecycle lifecycle, IFramework framework, ILogService log,
        Func<IEnumerable<nint>> ownAddons, IFocusState focusState)
    {
        _lifecycle = lifecycle;
        _framework = framework;
        _log = log;
        _ownAddons = ownAddons;
        _focusState = focusState;
        _lifecycle.RegisterListener(AddonEvent.PreOpen, OnLifecycle);
        _lifecycle.RegisterListener(AddonEvent.PreHide, OnLifecycle);
        _lifecycle.RegisterListener(AddonEvent.PreFinalize, OnLifecycle);
    }

    public void Dispose() => _lifecycle.UnregisterListener(OnLifecycle);

    /// <summary>Removes every focus reference to the own addon before it closes. Any thread.</summary>
    public void ClearFor(nint addon)
    {
        if (addon == 0) return;
        if (_framework.IsInFrameworkUpdateThread)
        {
            Clean(addon, true, "close");
            return;
        }
        try
        {
            if (!_framework.RunOnFrameworkThread(() => Clean(addon, true, "close")).Wait(OffThreadWait))
                _log.Warning(nameof(ClearFor), $"focus cleanup for 0x{addon:X} did not finish within {OffThreadWait.TotalSeconds} s",
                             new EKEventId(0, TextSource.None));
        }
        catch (Exception ex)
        {
            _log.Warning(nameof(ClearFor), ex.Message, new EKEventId(0, TextSource.None));
        }
    }

    private void OnLifecycle(AddonEvent type, AddonArgs args) => Handle(type, (nint)args.Addon.Address);

    internal void Handle(AddonEvent type, nint addon)
    {
        switch (type)
        {
            case AddonEvent.PreOpen:
                Clean(addon, false, type.ToString());
                break;
            case AddonEvent.PreHide:
                Clean(addon, true, type.ToString());
                break;
            case AddonEvent.PreFinalize:
                if (OwnAddons().Contains(addon)) Clean(addon, true, type.ToString());
                break;
        }
    }

    private void Clean(nint addon, bool addonIsClosing, string reason)
    {
        var own = OwnAddons();
        if (own.Count == 0) return;
        var closing = addonIsClosing && addon != 0 && own.Contains(addon) ? addon : 0;
        var state = _focusState.Read(own);
        var closingNodes = closing == 0
            ? NoNodes
            : state.OwnAddons.FirstOrDefault(a => a.Addon == closing).LiveNodes ?? NoNodes;
        var plan = AddonFocusCleanup.Compute(state, closing, closingNodes);
        if (plan.IsEmpty) return;
        _focusState.Apply(plan);
        _log.Debug(nameof(Clean),
            $"{reason} 0x{addon:X}: focus nodes reset {plan.ResetFocusNodeOf.Count}, entries cleared {plan.ClearEntryIndices.Count}, " +
            $"focused node {plan.ResetFocusedNode}, collision node {plan.ResetIntersectingCollisionNode}",
            new EKEventId(0, TextSource.None));
    }

    private List<nint> OwnAddons() => _ownAddons().Where(a => a != 0).Distinct().ToList();
}

/// <summary>Native <see cref="IFocusState"/> on <c>AtkStage</c>. Framework thread only.</summary>
public sealed unsafe class NativeFocusState : IFocusState
{
    private const int MaxComponentDepth = 6;

    public FocusStateSnapshot Read(IReadOnlyList<nint> ownAddons)
    {
        var addons = new List<OwnAddonSnapshot>(ownAddons.Count);
        foreach (var ptr in ownAddons)
        {
            var addon = (AtkUnitBase*)ptr;
            var nodes = new HashSet<nint>();
            CollectNodes(&addon->UldManager, nodes, 0);
            addons.Add(new OwnAddonSnapshot(ptr, (nint)addon->FocusNode, nodes));
        }

        var entries = new List<FocusEntrySnapshot>();
        nint focusedNode = 0, intersecting = 0;
        var stage = AtkStage.Instance();
        if (stage != null)
        {
            var input = stage->AtkInputManager;
            if (input != null)
            {
                var i = 0;
                foreach (ref var e in input->FocusList)
                {
                    if (e.AtkEventListener != null || e.AtkEventTarget != null)
                        entries.Add(new FocusEntrySnapshot(i, (nint)e.AtkEventListener, (nint)e.AtkEventTarget));
                    i++;
                }
                focusedNode = (nint)input->FocusedNode;
            }
            if (stage->AtkCollisionManager != null)
                intersecting = (nint)stage->AtkCollisionManager->IntersectingCollisionNode;
        }
        return new FocusStateSnapshot(addons, entries, focusedNode, intersecting);
    }

    public void Apply(FocusCleanupPlan plan)
    {
        foreach (var ptr in plan.ResetFocusNodeOf)
            ((AtkUnitBase*)ptr)->FocusNode = null;

        var stage = AtkStage.Instance();
        if (stage == null) return;
        var input = stage->AtkInputManager;
        if (input != null)
        {
            foreach (var index in plan.ClearEntryIndices)
            {
                ref var e = ref input->FocusList[index];
                e.AtkEventListener = null;
                e.AtkEventTarget = null;
                e.FocusParam = 0;
            }
            if (plan.ResetFocusedNode) input->FocusedNode = null;
        }
        if (plan.ResetIntersectingCollisionNode && stage->AtkCollisionManager != null)
            stage->AtkCollisionManager->IntersectingCollisionNode = null;
    }

    private static void CollectNodes(AtkUldManager* uld, HashSet<nint> nodes, int depth)
    {
        if (uld == null || uld->NodeList == null || depth > MaxComponentDepth) return;
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null) continue;
            nodes.Add((nint)node);
            if ((ushort)node->Type < 1000) continue;
            var component = ((AtkComponentNode*)node)->Component;
            if (component != null) CollectNodes(&component->UldManager, nodes, depth + 1);
        }
    }
}
