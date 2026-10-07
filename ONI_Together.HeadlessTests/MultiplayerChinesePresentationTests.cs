using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class MultiplayerChinesePresentationTests
{
    internal static void Verify()
    {
        string directory = Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/Multiplayer/Integration/Presentation");
        foreach (string path in Directory.GetFiles(directory, "*.cs"))
        {
            var errors = CSharpSyntaxTree.ParseText(File.ReadAllText(path)).GetDiagnostics()
                .Where(item => item.Severity == DiagnosticSeverity.Error).ToArray();
            if (errors.Length != 0)
                throw new InvalidOperationException(path + ": " + string.Join("; ", errors.AsEnumerable()));
        }
        string source = File.ReadAllText(Path.Combine(directory, "MultiplayerText.cs"));
        const string fixture = """
            using System;
            using ONI_Together.Multiplayer.Integration.Presentation;
            public static class Localization
            {
                public sealed class Locale { public string Code; }
                public static Locale Current;
                public static bool Throw;
                public static Locale GetLocale()
                    => Throw ? throw new InvalidOperationException("not initialized") : Current;
            }
            public static class ChinesePresentationProbe
            {
                public static void Run()
                {
                    foreach (string code in new[] { "zh", "zh-CN", "zh_TW", "ZH-hans" })
                    {
                        Localization.Current = new Localization.Locale { Code = code };
                        Check(MultiplayerText.Get("JOIN") == "加入", code);
                        Check(MultiplayerText.Get("That port will not work.") == "端口无效。", "port");
                        Check(MultiplayerText.Get("the lobby password does not match this host's lobby password.")
                            == "房间密码不正确，请重新输入。", "password");
                        Check(MultiplayerText.Format("{0} invited you to {1}", "{0} 邀请你加入 {1}", "JOIN", "My {colony}")
                            == "JOIN 邀请你加入 My {colony}", "names must remain literal");
                        Check(MultiplayerText.Get("new unknown failure") == "new unknown failure", "unknown detail");
                    }
                    foreach (string code in new[] { "en", "en-US", "fr", "zho", "" })
                    {
                        Localization.Current = new Localization.Locale { Code = code };
                        Check(MultiplayerText.Get("JOIN") == "JOIN", "English fallback");
                        Check(MultiplayerText.Format("{0} players", "{0} 位玩家", 2) == "2 players", "format fallback");
                    }
                    Localization.Current = null;
                    Check(MultiplayerText.Get("JOIN") == "JOIN", "missing locale");
                    Check(MultiplayerText.Get(null) == "", "null text");
                    Localization.Throw = true;
                    Check(MultiplayerText.Get("JOIN") == "JOIN", "early initialization");
                }
                private static void Check(bool value, string detail)
                {
                    if (!value) throw new InvalidOperationException(detail);
                }
            }
            """;
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("ChinesePresentation_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(fixture)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success)
            throw new InvalidOperationException("Chinese presentation probe failed: "
                + string.Join("; ", result.Diagnostics));
        Assembly.Load(bytes.ToArray()).GetType("ChinesePresentationProbe")!
            .GetMethod("Run")!.Invoke(null, null);
    }
}
