// KamiToolKit (latest) relocated several core types out of the root/`Premade`
// namespaces. These global usings keep the existing per-file using lists working
// after the migration without editing every Native window file:
//   - NativeAddon, NodeBase, ComponentNode -> KamiToolKit.Core.Primitives
//   - SimpleImageNode, SimpleNineGridNode -> KamiToolKit.UI.Nodes.Simplified
global using KamiToolKit.Core.Primitives;
global using KamiToolKit.UI.Nodes.Simplified;
