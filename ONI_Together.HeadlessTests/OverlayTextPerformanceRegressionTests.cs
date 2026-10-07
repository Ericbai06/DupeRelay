using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ONI_Together.HeadlessTests;

internal static class OverlayTextPerformanceRegressionTests
{
    internal static void Verify()
    {
        string presentation = Path.Combine(Directory.GetCurrentDirectory(), "ONI_Together/Multiplayer/Integration/Presentation");
        Type probe = Compile(File.ReadAllText(Path.Combine(presentation, "NativeOverlayLabels.cs")));
        long[] counts = (long[])probe.GetMethod("Run")!.Invoke(null, [600, 1])!;
        Require(counts[0] == 0, "Stationary native text still writes Unity/TMP properties on every repaint.");
        Require(counts[1] == 600, "Font must be refreshed once per repaint so language changes remain visible.");
        Require(counts[2] == 2, "Moving a label must update its clip position/size without rewriting text style.");
        Require(counts[3] == 1 && counts[4] == 0 && counts[5] == 1,
            "Hide/show must transition once and remain idempotent.");
        Require(counts[6] == 1, "Replacing the localized font must update the existing label.");
        Require(counts[7] == 4 && counts[8] == 0 && counts[9] == 1,
            "Scroll clipping must reposition both rectangles once and hide text leaving the viewport.");
        VerifySemanticTextCache();
        string overlay = File.ReadAllText(Path.Combine(presentation, "PlayerPresenceOverlay.cs"));
        Require(overlay.Contains("bool repaint = Event.current.type == EventType.Repaint", StringComparison.Ordinal)
            && overlay.Contains("if (repaint) _nativeLabels.Draw", StringComparison.Ordinal)
            && overlay.Contains("if (GUI.Button(", StringComparison.Ordinal),
            "Only visual work should be gated to repaint; controls must retain input events.");
        string lag = File.ReadAllText(Path.Combine(presentation, "SessionLagIndicator.cs"));
        Require(lag.Contains("if (Event.current.type != EventType.Repaint) return", StringComparison.Ordinal)
            && lag.Contains("_measuredMessage != _message || _measuredWidth != width || _measuredFontSize != fontSize", StringComparison.Ordinal),
            "Noninteractive status geometry must only remeasure changed content or dimensions.");
        Console.WriteLine("Overlay text work probe: 12 stationary labels x 600 repaints: "
            + counts[0] + " repeated Unity/TMP writes, " + counts[1] + " font lookups.");
    }

    private static void VerifySemanticTextCache()
    {
        var peer = new ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceSnapshot(
            0, 1, 1, 1, 1, false, 1, 1, 1, 1, "DigTool", "Ada");
        Type type = peer.GetType().Assembly.GetType("ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceTextCache", true)!;
        object cache = Activator.CreateInstance(type, true)!;
        var update = (System.Action<ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceSnapshot, bool, bool, Func<string,string>>)
            type.GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate(
                typeof(System.Action<ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceSnapshot, bool, bool, Func<string,string>>), cache);
        int formats = 0;
        Func<string,string> describe = tool => { formats++; return tool; };
        update(peer, false, false, describe);
        string row = (string)type.GetProperty("Row", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cache)!;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) update(peer, false, false, describe);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(allocated == 0, "Stable peer text checks must not allocate replacement strings.");
        Console.WriteLine("Peer copy cache: 1,000 unchanged updates allocated " + allocated + " bytes; formatting calls=" + formats + ".");
        Require(formats == 1, "Stable peer text must be formatted once, not once per repaint.");
        var moved = new ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceSnapshot(
            0, 9, 9, 20, 20, false, 1, 1, 20, 20, "DigTool", "Ada");
        update(moved, false, false, describe);
        Require(formats == 1 && ReferenceEquals(row, type.GetProperty("Row", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cache)),
            "New coordinate packets must not rebuild unchanged copy.");
        update(moved, true, false, describe);
        update(moved, false, false, describe);
        update(moved, false, true, describe);
        Require(formats == 4, "Action expiry and language changes must each invalidate cached text.");
        var dragging = new ONI_Together.Multiplayer.Integration.Presentation.PlayerPresenceSnapshot(
            1, 9, 9, 20, 20, true, 1, 1, 20, 20, "CancelTool", "Grace");
        update(dragging, false, true, describe);
        Require(formats == 5, "Name/world/tool/drag changes must refresh visible copy.");
    }

    internal static Type Compile(string source)
    {
        string[] trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("OverlayWrites_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source), CSharpSyntaxTree.ParseText(Stubs)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Require(result.Success, "Native overlay extraction failed: " + string.Join("; ", result.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("Probe")!;
    }

    private static void Require(bool condition, string failure)
    { if (!condition) throw new InvalidOperationException(failure); }

    private const string Stubs = """
        using System;
        using System.Collections.Generic;
        public static class Counts { public static long Writes, Fonts; public static void Reset(){ Writes=Fonts=0; } }
        namespace UnityEngine {
          public class Object {}
          public struct Vector2 { public float x,y; public Vector2(float x,float y){this.x=x;this.y=y;} }
          public struct Rect {
            public float x,y,width,height;
            public Rect(float x,float y,float width,float height){this.x=x;this.y=y;this.width=width;this.height=height;}
            public float xMin=>x; public float yMin=>y; public float xMax=>x+width; public float yMax=>y+height;
            public Vector2 size=>new(width,height);
            public static Rect MinMaxRect(float a,float b,float c,float d)=>new(a,b,c-a,d-b);
            public override bool Equals(object value)=>value is Rect r && x==r.x && y==r.y && width==r.width && height==r.height;
            public override int GetHashCode()=>HashCode.Combine(x,y,width,height);
            public static bool operator ==(Rect a,Rect b)=>a.Equals(b); public static bool operator !=(Rect a,Rect b)=>!a.Equals(b);
          }
          public struct Color {
            public float r,g,b,a; public Color(float r,float g,float b,float a=1){this.r=r;this.g=g;this.b=b;this.a=a;}
            public override bool Equals(object value)=>value is Color c && r==c.r && g==c.g && b==c.b && a==c.a;
            public override int GetHashCode()=>HashCode.Combine(r,g,b,a);
            public static bool operator ==(Color a,Color b)=>a.Equals(b); public static bool operator !=(Color a,Color b)=>!a.Equals(b);
          }
          public static class Mathf { public static float Max(float a,float b)=>Math.Max(a,b); public static float Min(float a,float b)=>Math.Min(a,b); }
          public class Component { public GameObject gameObject; }
          public class Transform:Component { public void SetParent(Transform p,bool keep){} }
          public class RectTransform:Transform {
            public Vector2 anchorMin{set{Counts.Writes++;}} public Vector2 anchorMax{set{Counts.Writes++;}}
            public Vector2 pivot{set{Counts.Writes++;}} public Vector2 anchoredPosition{set{Counts.Writes++;}}
            public Vector2 sizeDelta{set{Counts.Writes++;}}
          }
          public enum RenderMode { ScreenSpaceOverlay }
          public class Canvas:Component { public RenderMode renderMode; public int sortingOrder; }
          public class GameObject {
            private readonly Dictionary<Type,object> components=new(); public Transform transform;
            public GameObject(string name,params Type[] types){ transform=GetComponent<RectTransform>(); foreach(var type in types)Get(type); }
            private object Get(Type type){if(components.TryGetValue(type,out var c))return c; c=Activator.CreateInstance(type);components[type]=c; ((Component)c).gameObject=this;return c;}
            public T GetComponent<T>() where T:class=>(T)Get(typeof(T));
            public void SetActive(bool value){Counts.Writes++;}
          }
        }
        namespace UnityEngine.UI { public class RectMask2D:UnityEngine.Component {} }
        namespace TMPro {
          public class TMP_FontAsset {}
          public enum TextWrappingModes { Normal } public enum TextOverflowModes { Ellipsis }
          public enum TextAlignmentOptions { Center=1, MidlineLeft=2 }
          public class TextMeshProUGUI:UnityEngine.Component {
            private string content;
            public UnityEngine.RectTransform rectTransform=>gameObject.GetComponent<UnityEngine.RectTransform>();
            public bool richText,raycastTarget,enableAutoSizing; public TextWrappingModes textWrappingMode; public TextOverflowModes overflowMode;
            public TMP_FontAsset font{set{Counts.Writes++;}} public float fontSize{set{Counts.Writes++;}}
            public UnityEngine.Color color{set{Counts.Writes++;}} public TextAlignmentOptions alignment{set{Counts.Writes++;}}
            public string text{get=>content;set{content=value;Counts.Writes++;}}
          }
        }
        public static class Localization { public static TMPro.TMP_FontAsset Asset=new(); public static TMPro.TMP_FontAsset FontAsset{get{Counts.Fonts++;return Asset;}} }
        namespace PeterHan.PLib.UI { public static class PUITuning { public static class Fonts {public static Style TextLightStyle=new();} public class Style {public TMPro.TMP_FontAsset sdfFont=new();} } }
        public static class Probe {
          public static long[] Run(int frames,int events) {
            var owner=new UnityEngine.GameObject("owner");
            var labels=new ONI_Together.Multiplayer.Integration.Presentation.NativeOverlayLabels(owner.transform);
            var area=new UnityEngine.Rect(1,2,100,30); var color=new UnityEngine.Color(1,1,1);
            void Frame(){labels.BeginFrame();for(int i=0;i<12;i++)labels.Draw(i.ToString(),area,"same",color,18);labels.EndFrame();}
            Frame(); Counts.Reset();
            for(int i=0;i<frames*events;i++)Frame();
            long stable=Counts.Writes, fonts=Counts.Fonts;
            labels.BeginFrame(); Counts.Reset(); labels.Draw("0",new UnityEngine.Rect(2,2,100,30),"same",color,18);long move=Counts.Writes;
            labels.EndFrame(); Counts.Reset(); labels.Hide();long hide=Counts.Writes;
            Counts.Reset();labels.Hide();long hideAgain=Counts.Writes;
            labels.BeginFrame();Counts.Reset();labels.Draw("0",new UnityEngine.Rect(2,2,100,30),"same",color,18);long show=Counts.Writes;
            Localization.Asset=new();labels.BeginFrame();Counts.Reset();labels.Draw("0",new UnityEngine.Rect(2,2,100,30),"same",color,18);long font=Counts.Writes;
            labels.BeginFrame();Counts.Reset();labels.Draw("0",new UnityEngine.Rect(2,2,100,30),"same",color,18,new UnityEngine.Rect(2,12,100,20));long clipped=Counts.Writes;
            labels.BeginFrame();Counts.Reset();labels.Draw("0",new UnityEngine.Rect(2,2,100,30),"same",color,18,new UnityEngine.Rect(2,12,100,20));long sameClip=Counts.Writes;
            labels.BeginFrame();Counts.Reset();labels.Draw("0",new UnityEngine.Rect(2,2,100,30),"same",color,18,new UnityEngine.Rect(2,40,100,20));labels.EndFrame();long outOfView=Counts.Writes;
            return new[]{stable,fonts,move,hide,hideAgain,show,font,clipped,sameClip,outOfView};
          }
        }
        """;
}
