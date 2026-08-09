using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    public sealed partial class NativeHarmonyTargetCatalog
    {
        private void RegisterInfrastructureTargets()
        {
            RegisterInfrastructure("game.update", Signature<Game>(
                "Update", typeof(void), false));
            RegisterInfrastructure("steam.manager-update", Signature<SteamManager>(
                "Update", typeof(void), false));
            RegisterInfrastructure(
                "menu.main-prefab-init",
                Signature<MainMenu>(nameof(MainMenu.OnPrefabInit),
                    typeof(void), false));
            RegisterInfrastructure(
                "menu.pause-configure-buttons",
                Signature<PauseScreen>("ConfigureButtonInfos",
                    typeof(void), false));
        }

        private void ResolveAll()
        {
            foreach (KeyValuePair<string, NativeMethodSignature> entry in _signatures)
                _resolved.Add(entry.Key, ResolveExact(entry.Key, entry.Value));
        }

        private static MethodInfo ResolveExact(
            string targetId,
            NativeMethodSignature signature)
        {
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic
                | (signature.IsStatic ? BindingFlags.Static : BindingFlags.Instance);
            MethodInfo[] matches = signature.DeclaringType
                .GetMethods(flags | BindingFlags.DeclaredOnly)
                .Where(signature.Matches)
                .ToArray();
            if (matches.Length != 1)
                throw new MissingMethodException(
                    $"Native Harmony target '{targetId}' resolved {matches.Length} exact matches; "
                    + $"expected one: {signature}");
            return matches[0];
        }

        private static NativeMethodSignature Signature<TDeclaring>(
            string methodName,
            Type returnType,
            bool isStatic,
            params Type[] parameterTypes)
            => new(new NativeMethodContract
            {
                DeclaringType = typeof(TDeclaring),
                MethodName = methodName,
                ParameterTypes = parameterTypes,
                ReturnType = returnType,
                IsStatic = isStatic
            });

        private static NativeMethodSignature Signature(
            Type declaringType,
            string methodName,
            Type returnType,
            bool isStatic,
            params Type[] parameterTypes)
            => new(new NativeMethodContract
            {
                DeclaringType = declaringType,
                MethodName = methodName,
                ParameterTypes = parameterTypes,
                ReturnType = returnType,
                IsStatic = isStatic
            });

        private void ValidateKInstantiateOverloadSet()
        {
            var expected = new HashSet<MethodInfo>
            {
                Get("util.kinstantiate.prefab"),
                Get("util.kinstantiate.position"),
                Get("util.kinstantiate.rotation"),
                Get("util.kinstantiate.parent")
            };
            MethodInfo[] actual = typeof(Util).GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic
                    | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == nameof(Util.KInstantiate)
                    && !method.ContainsGenericParameters
                    && method.ReturnType == typeof(UnityEngine.GameObject))
                .ToArray();
            if (actual.Length != expected.Count
                || actual.Any(method => !expected.Contains(method)))
                throw new MissingMethodException(
                    "Native Util.KInstantiate overload set differs from the exact native seam.");
        }

        internal static void ValidateNativeAssemblyFingerprint()
        {
            string path = typeof(Game).Assembly.Location;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    "Native Assembly-CSharp location is unavailable.");
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            string actual = string.Concat(
                sha.ComputeHash(stream).Select(value => value.ToString("x2")));
            if (!string.Equals(actual, AssemblySha256, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"Native Assembly-CSharp fingerprint mismatch: {actual}.");
        }
    }
}
