# Windows - greyed out = unusable (`NodeState`)

Moved verbatim from `Echokraut/Windows/CLAUDE.md` on 2026-12-14 (size budget). Does not load by itself - read it before dimming or disabling a control.

## ⚠ Greyed out = unusable — always go through `NodeState`
Alpha is cosmetic: ATK delivers hover, press animation and click to a node whatever its alpha is.
A control that only had its alpha lowered still fires its handler — found in practice on the wrapper
Update button, which kept reinstalling the release after the update had already run.

**`Echotools.UI.NodeState.SetEnabled(node, enabled)` is the single place that gets this right**, and
`NativeNodeFactory.Dim(node, enabled)` is just its local alias (kept because ~76 call sites use that
name). It lives in Echotools so every plugin inherits the rule. What it does:
- `INodeEnableState` implementers disable themselves (escape hatch, see below);
- otherwise any `ComponentNode` — buttons, checkboxes, sliders, text inputs, dropdowns — gets
  `AtkComponentBase.SetEnabledState`, the game's own disabled state;
- otherwise a plain node loses its mouse flags (`RespondToMouse | HasCollision | EmitsEvents`), and
  enabling restores **exactly** the ones that were taken, never a superset.

Consequences to keep in mind:
- **Writes happen only on a state change.** `NodeState` remembers the last applied state per node in a
  `ConditionalWeakTable`, deliberately *not* by reading it back off the node — the native disabled
  state may change the node's appearance, which would make an alpha-derived comparison flip every
  frame and turn this into the per-frame ATK write the conventions warn about. A node it has never
  touched counts as enabled/opaque, which is how KamiToolKit creates them.
- **`DynamicIconButtonNode` is the escape-hatch case.** It is a button component, but its click
  arrives as a raw `MouseClick` on its inner `ImageNode`, which `SetEnabledState` knows nothing about.
  It therefore implements `INodeEnableState.ApplyEnabled`, which flips both. **Never set
  `IsEnabled` on one of these directly** — that dims it and leaves the click alive. Call
  `ApplyEnabled` when you manage the dimming yourself (per-clip play/generate buttons, Game Data
  Tools button), or `NodeState.SetEnabled` when you want the standard dim too.
- **A handler that must not run in a state should still say so itself.** The wrapper update button
  routes both the `Dim` call and its handler's early-return through
  `WrapperUpdatePolicy.IsButtonActionable(state)`, so look and behaviour cannot drift apart.
- **⚠ Radio-style selectors never dim the selected option.** Engine tab Local/Remote/None and the wizard's
  AllTalk/EchokrauTTS highlight the selected choice through `NativeNodeFactory.ApplyChoiceState` (gold text, no
  background tint: KamiToolKit's hover/press timeline overwrites AddColor). It stays enabled, so its handler must
  return early through `EngineChoiceView.ClickApplies(selected)`. A batch or install dims all of them (disabled wins
  over selected). Never mark the selected one by dimming it: `NodeState` really disables it.
