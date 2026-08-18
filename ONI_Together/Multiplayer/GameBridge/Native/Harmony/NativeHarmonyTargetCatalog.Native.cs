using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyTargetCatalog
    {
        partial void RegisterNativeTargets()
        {
            RegisterNative("game.sim-subtick", Signature<StateMachineUpdater>(
                nameof(StateMachineUpdater.AdvanceOneSimSubTick), typeof(void), false));
            RegisterNative("save.save", Signature<SaveLoader>(
                nameof(SaveLoader.Save), typeof(string), false,
                typeof(string), typeof(bool), typeof(bool)));
            RegisterNative("save.active-path", Signature<SaveLoader>(
                nameof(SaveLoader.GetActiveSaveFilePath), typeof(string), true));
            RegisterNative("game.start-delayed", Signature<Game>(
                nameof(Game.StartDelayed), typeof(void), false,
                typeof(int), typeof(System.Action)));
            RegisterNative("ambience.late-update", Signature<AmbienceManager>(
                nameof(AmbienceManager.LateUpdate), typeof(void), false));
            RegisterNative("interface-tool.late-update", Signature<InterfaceTool>(
                nameof(InterfaceTool.LateUpdate), typeof(void), false));
            // World.LateUpdate drives this, and it walks particle state that
            // belongs to the world being swapped out. Reloading with liquid in
            // flight crashed the process natively in
            // FallingWater:UpdateParticles -- no managed frame of ours on the
            // stack -- which is what a joiner's second world load hit.
            RegisterNative("falling-water.update-particles", Signature<FallingWater>(
                nameof(FallingWater.UpdateParticles), typeof(void), false,
                typeof(float)));
            RegisterNative("mono.start-coroutine.enumerator", Signature<MonoBehaviour>(
                nameof(MonoBehaviour.StartCoroutine), typeof(Coroutine), false,
                typeof(IEnumerator)));
            RegisterNative("mono.start-coroutine.name", Signature<MonoBehaviour>(
                nameof(MonoBehaviour.StartCoroutine), typeof(Coroutine), false,
                typeof(string)));
            RegisterNative("mono.start-coroutine.argument", Signature<MonoBehaviour>(
                nameof(MonoBehaviour.StartCoroutine), typeof(Coroutine), false,
                typeof(string), typeof(object)));
            RegisterNative("building.build", Signature<BuildingDef>(
                nameof(BuildingDef.Build), typeof(GameObject), false,
                typeof(int), typeof(Orientation), typeof(Storage), typeof(IList<Tag>),
                typeof(float), typeof(string), typeof(bool), typeof(float)));
            RegisterNative("building.try-place", Signature<BuildingDef>(
                nameof(BuildingDef.TryPlace), typeof(GameObject), false,
                typeof(GameObject), typeof(Vector3), typeof(Orientation), typeof(IList<Tag>),
                typeof(string), typeof(bool), typeof(int)));
            RegisterNative("building.try-replace-tile", Signature<BuildingDef>(
                nameof(BuildingDef.TryReplaceTile), typeof(GameObject), false,
                typeof(GameObject), typeof(Vector3), typeof(Orientation), typeof(IList<Tag>),
                typeof(string), typeof(int)));
            Register("substance.spawn-resource", Signature<Substance>(
                nameof(Substance.SpawnResource), typeof(GameObject), false,
                typeof(Vector3), typeof(float), typeof(float), typeof(byte), typeof(int),
                typeof(bool), typeof(bool), typeof(bool)));
            RegisterNative("util.destroy-game-object", Signature(typeof(Util),
                nameof(Util.KDestroyGameObject), typeof(void), true, typeof(GameObject)));
            RegisterNative("util.kinstantiate.prefab", Signature(typeof(Util),
                nameof(Util.KInstantiate), typeof(GameObject), true,
                typeof(GameObject), typeof(GameObject), typeof(string)));
            RegisterNative("util.kinstantiate.position", Signature(typeof(Util),
                nameof(Util.KInstantiate), typeof(GameObject), true,
                typeof(GameObject), typeof(Vector3)));
            RegisterNative("util.kinstantiate.rotation", Signature(typeof(Util),
                nameof(Util.KInstantiate), typeof(GameObject), true,
                typeof(GameObject), typeof(Vector3), typeof(Quaternion),
                typeof(GameObject), typeof(string), typeof(bool), typeof(int)));
            RegisterNative("util.kinstantiate.parent", Signature(typeof(Util),
                nameof(Util.KInstantiate), typeof(GameObject), true,
                typeof(Component), typeof(GameObject), typeof(string)));
        }
    }
}
