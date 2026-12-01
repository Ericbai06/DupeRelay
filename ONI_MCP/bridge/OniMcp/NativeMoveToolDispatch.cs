using System;
using System.Reflection;

namespace OniAgentMcp
{
    // SetMoveToLocation is the native player's command boundary and the optional
    // multiplayer mod's canonical ingress. Keep its UI selection context local
    // to this dispatch; activating the tool would create unrelated UI previews.
    internal static class NativeMoveToolDispatch
    {
        private static readonly Guid SupportedGameModule = new Guid("20cdadc4-12bf-48a5-b773-8fca8b598338");
        private static Binding binding;

        internal static void Dispatch(MoveToLocationTool tool, Navigator navigator, Movable movable, int cell)
        {
            if (tool == null) throw new BridgeException("move_unavailable", "The native move tool is not initialized.");
            if ((navigator == null) == (movable == null))
                throw new BridgeException("invalid_argument", "A move dispatch requires exactly one native target route.");
            if (binding == null) binding = Discover(SupportedGameModule);
            binding.Invoke(tool, navigator, movable, cell);
        }

        // The expected module comes only from the fixed production constant.
        // Linked production tests use their substitute module to exercise the
        // exact binding/context restoration without executing the Unity engine.
        internal static Binding Discover(Guid expectedModule)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            Type type = typeof(MoveToLocationTool);
            var navigator = type.GetField("targetNavigator", fields);
            var movable = type.GetField("targetMovable", fields);
            var setter = type.GetMethod("SetMoveToLocation", fields | BindingFlags.ExactBinding, null, new[] { typeof(int) }, null);
            if (type.Module.ModuleVersionId != expectedModule || navigator?.FieldType != typeof(Navigator)
                || movable?.FieldType != typeof(Movable) || setter == null || setter.ReturnType != typeof(void)
                || setter.IsStatic || setter.IsGenericMethod || !setter.IsPrivate)
                throw new BridgeException("unsupported_game_version", "Native move command binding differs from supported game build 744825.");
            return new Binding(navigator, movable, setter);
        }

        internal sealed class Binding
        {
            private readonly FieldInfo navigatorField, movableField;
            private readonly MethodInfo setter;
            internal Binding(FieldInfo navigatorField, FieldInfo movableField, MethodInfo setter)
            { this.navigatorField = navigatorField; this.movableField = movableField; this.setter = setter; }

            internal void Invoke(MoveToLocationTool tool, Navigator navigator, Movable movable, int cell)
            {
                object previousNavigator = navigatorField.GetValue(tool);
                object previousMovable = movableField.GetValue(tool);
                try
                {
                    navigatorField.SetValue(tool, navigator);
                    movableField.SetValue(tool, movable);
                    setter.Invoke(tool, new object[] { cell });
                }
                catch (TargetInvocationException error)
                {
                    throw new BridgeException("native_action_failed", "The native move command failed; inspect state before retrying.", error.InnerException ?? error);
                }
                finally
                {
                    try { navigatorField.SetValue(tool, previousNavigator); }
                    finally { movableField.SetValue(tool, previousMovable); }
                }
            }
        }
    }
}
