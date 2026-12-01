using HarmonyLib;
using UnityEngine;

namespace OniAgentMcp
{
    public sealed class Mod : KMod.UserMod2
    {
        public override void OnLoad(Harmony harmony)
        {
            base.OnLoad(harmony);
            var root = new GameObject("ONI Agent MCP");
            Object.DontDestroyOnLoad(root);
            root.AddComponent<BridgeRuntime>();
        }
    }
}
