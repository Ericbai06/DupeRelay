using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using BreathState = GameStateMachine<BreathMonitor, BreathMonitor.Instance, IStateMachineTarget, object>.State;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>
    /// Keeps the stock render cadence in local worlds and runs the same periodic
    /// breath-recovery query from canonical SIM_1000ms in multiplayer worlds.
    /// Both registrations exist for the definition's entire lifetime, so menu
    /// initialization and subsequent session changes cannot select a stale rate.
    /// </summary>
    internal static class NativeBreathRecoveryClockPatch
    {
        private static readonly MethodInfo Periodic = AccessTools.DeclaredMethod(typeof(BreathMonitor),
            "UpdateRecoverBreathCell", new[] { typeof(BreathMonitor.Instance), typeof(float) });
        private static readonly MethodInfo Enter = AccessTools.DeclaredMethod(typeof(BreathMonitor),
            "UpdateRecoverBreathCell", new[] { typeof(BreathMonitor.Instance) });
        private static readonly MethodInfo Update = AccessTools.DeclaredMethod(typeof(BreathState),
            "Update", new[] { typeof(Action<BreathMonitor.Instance, float>), typeof(UpdateRate), typeof(bool) });

        internal static void Install(HarmonyLib.Harmony harmony)
        {
            if (harmony == null) throw new ArgumentNullException(nameof(harmony));
            MethodInfo target = AccessTools.DeclaredMethod(typeof(BreathMonitor), "InitializeStates",
                new[] { typeof(StateMachine.BaseState).MakeByRefType() })
                ?? throw new MissingMethodException(typeof(BreathMonitor).FullName, "InitializeStates");
            Validate(target, PatchProcessor.GetOriginalInstructions(target));
            harmony.Patch(target, transpiler: new HarmonyMethod(AccessTools.Method(
                typeof(NativeBreathRecoveryClockPatch), nameof(Transpiler))));
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            List<CodeInstruction> body = instructions.ToList();
            Validate(__originalMethod, body);
            MethodInfo replacement = AccessTools.Method(typeof(NativeBreathRecoveryClockPatch), nameof(Register));
            foreach (CodeInstruction instruction in body)
            {
                if (!instruction.Calls(Update)) { yield return instruction; continue; }
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
        }

        internal static BreathState Register(BreathState state, Action<BreathMonitor.Instance, float> callback,
            UpdateRate rate, bool loadBalance)
        {
            if (state == null || callback == null || callback.Target != null || callback.Method != Periodic
                || rate != UpdateRate.RENDER_1000ms || !loadBalance)
                throw new InvalidOperationException("Unverified BreathMonitor periodic registration.");
            state.Update((smi, dt) =>
            {
                if (!CanonicalSessionWindow.IsOpen && !NativeHarmonyBootstrap.TerminalWorldBlocksSimulation())
                    callback(smi, dt);
            }, rate, loadBalance);
            return state.Update((smi, dt) =>
            {
                if (!CanonicalSessionWindow.IsOpen || NativeHarmonyBootstrap.TerminalWorldBlocksSimulation()) return;
                if (!NativeHarmonyBootstrap.IsExecutingCanonicalTick)
                    throw new InvalidOperationException("Breath recovery SIM update is outside its canonical execution lease.");
                callback(smi, dt);
            }, UpdateRate.SIM_1000ms, loadBalance);
        }

        private static void Validate(MethodBase method, IEnumerable<CodeInstruction> instructions)
        {
            if (method is not MethodInfo info || info.DeclaringType != typeof(BreathMonitor)
                || info.Name != "InitializeStates" || info.IsStatic || info.ContainsGenericParameters
                || info.ReturnType != typeof(void) || info.GetParameters().Length != 1
                || info.GetParameters()[0].ParameterType != typeof(StateMachine.BaseState).MakeByRefType()
                || !info.GetParameters()[0].IsOut || Periodic == null || Enter == null || Update == null)
                throw new InvalidOperationException("Unverified BreathMonitor definition signature.");
            List<CodeInstruction> body = instructions.ToList();
            int call = body.FindIndex(instruction => instruction.Calls(Update));
            if (body.Count(instruction => instruction.Calls(Update)) != 1
                || body.Count(instruction => instruction.opcode == OpCodes.Ldftn && Equals(instruction.operand, Periodic)) != 1
                || body.Count(instruction => instruction.opcode == OpCodes.Ldftn && Equals(instruction.operand, Enter)) != 1
                || call < 2 || body[call].opcode != OpCodes.Callvirt
                || body[call - 1].opcode != OpCodes.Ldc_I4_1
                || !LoadsInteger(body[call - 2], (int)UpdateRate.RENDER_1000ms))
                throw new InvalidOperationException("BreathMonitor Enter/periodic registration IL changed.");
        }

        private static bool LoadsInteger(CodeInstruction instruction, int value)
            => instruction.opcode == OpCodes.Ldc_I4 && Equals(instruction.operand, value)
                || instruction.opcode == OpCodes.Ldc_I4_S && Convert.ToInt32(instruction.operand) == value
                || instruction.opcode == OpCodes.Ldc_I4_0 && value == 0
                || instruction.opcode == OpCodes.Ldc_I4_1 && value == 1
                || instruction.opcode == OpCodes.Ldc_I4_2 && value == 2
                || instruction.opcode == OpCodes.Ldc_I4_3 && value == 3
                || instruction.opcode == OpCodes.Ldc_I4_4 && value == 4
                || instruction.opcode == OpCodes.Ldc_I4_5 && value == 5
                || instruction.opcode == OpCodes.Ldc_I4_6 && value == 6
                || instruction.opcode == OpCodes.Ldc_I4_7 && value == 7
                || instruction.opcode == OpCodes.Ldc_I4_8 && value == 8;
    }
}
