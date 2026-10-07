using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeBuildingEnabledPolicyRegressionTests
{
    private static void VerifyTargetDiagnostics(string root)
    {
        string Read(string file) => File.ReadAllText(Path.Combine(root, "ONI_Together/Multiplayer/GameBridge/Native", file));
        var port = CSharpSyntaxTree.ParseText(Read("NativeTargetHandlePort.cs"), new CSharpParseOptions(preprocessorSymbols: new[] { "DEBUG" })).GetRoot();
        string Method(string name) => port.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == name).ToString();
        string capture = port.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "TryCapture" && m.ParameterList.Parameters[0].Type!.ToString() == "GameObject").ToString();
        string handle = port.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "NativeTargetHandle").ToString();
        var lifecycle = CSharpSyntaxTree.ParseText(Read("NativeLifecyclePatchAdapter.cs"), new CSharpParseOptions(preprocessorSymbols: new[] { "DEBUG" })).GetRoot();
        string describeLifecycle = lifecycle.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "DescribeBindingForDiagnostics").ToString();
        string source = TargetDiagnosticsFixture.Replace("/* HANDLE */", handle).Replace("/* CAPTURE */", capture)
            .Replace("/* INSPECT */", Method("DescribeCaptureForDiagnostics")).Replace("/* BINDING */", Method("DescribeBinding"))
            .Replace("/* TO_TARGET */", Method("ToTarget")).Replace("/* LIFECYCLE */", describeLifecycle);
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(LifecycleRegistry).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("EnabledTargetDiagnostics_" + Guid.NewGuid(),
            new[] { CSharpSyntaxTree.ParseText(source) }, refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success) throw new InvalidOperationException(string.Join(";", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(stream.ToArray()).GetType("TargetDiagnosticsProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException error) when (error.InnerException != null) { throw new InvalidOperationException(error.InnerException.Message, error.InnerException); }
    }

    private const string TargetDiagnosticsFixture = """
using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Entity;
using ONI_Together.Multiplayer.Common.Protocol;
using UnityEngine;
namespace UnityEngine {
 public class GameObject {public bool Destroyed;public int World=0,Cell=95760;public KPrefabID Prefab=new();public ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity View;public T GetComponent<T>()where T:class=>View as T??Prefab as T;}
 public static class Extensions {public static bool IsNullOrDestroyed(this GameObject value)=>value.Destroyed;public static int GetMyWorldId(this GameObject value)=>value.World;}
}
public class KPrefabID{public string PrefabTag="CeilingLight";}
public static class Grid{public static int PosToCell(GameObject value)=>value.Cell;}
namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation {public static class LoadedPrefabIdentity {public static bool TryGetSavedId(KPrefabID prefab,out int saved){saved=126065;return prefab!=null;}}}
namespace ONI_Together.Multiplayer.GameBridge.Native {
 public class NativeIdentity{public long NetId=192,LifecycleRevision=2;public int Family=1;}
 public class NativeTargetHandlePort {
  /* HANDLE */
  private readonly Dictionary<long,NativeTargetHandle> _handles=new();
  public void AddForTest(EntityLifecycleIdentity identity,GameObject value)=>_handles.Add(identity.NetId,new NativeTargetHandle(new ExpectedBindingDescriptor(identity),value));
  /* CAPTURE */
  /* INSPECT */
  /* BINDING */
  /* TO_TARGET */
 }
 public class NativeLifecyclePatchAdapter {
  private static NativeLifecyclePatchAdapter _installed;
  private readonly LifecycleRegistry _lifecycles;
  public NativeLifecyclePatchAdapter(LifecycleRegistry registry){_lifecycles=registry;_installed=this;}
  /* LIFECYCLE */
 }
}
public static class TargetDiagnosticsProbe {
 static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);}
 public static void Run(){
  var registry=new LifecycleRegistry(new EntityIdAllocator(),new ONI_Together.Multiplayer.Integration.Bootstrap.ProductionLifecycleEventLedger());var identity=new EntityLifecycleIdentity(192,2,new EntityAllocationDescriptor(EntityFamily.Building,999,0));registry.Admit(identity);
  var lifecycle=new ONI_Together.Multiplayer.GameBridge.Native.NativeLifecyclePatchAdapter(registry);
  var port=new ONI_Together.Multiplayer.GameBridge.Native.NativeTargetHandlePort();var lamp=new GameObject{View=new ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity()};
  var before=registry.CaptureSnapshot();string missing=port.DescribeCaptureForDiagnostics(lamp);
  Check(missing.Contains("niNet=192")&&missing.Contains("exactReferenceBound=False")&&missing.Contains("lookup=Missing"),"positive saved NI incorrectly proved bound");
  Check(!port.TryCapture(lamp,CommandScope.Building,out _),"diagnostic admitted missing target");
  var other=new GameObject{View=new ONI_Together.Multiplayer.GameBridge.Native.NativeIdentity()};port.AddForTest(identity,other);
  string wrong=port.DescribeCaptureForDiagnostics(lamp);Check(wrong.Contains("niKeyHandlePresent=True")&&wrong.Contains("niKeySameObject=False")&&wrong.Contains("exactReferenceBound=False"),"same NI different GO lost distinction");
  Check(!port.TryCapture(lamp,CommandScope.Building,out _),"diagnostic rebound another object");
  Check(registry.CaptureSnapshot().Entries.Single().State==before.Entries.Single().State&&registry.CaptureSnapshot().Entries.Single().ExpectedBinding.Equals(before.Entries.Single().ExpectedBinding),"inspection mutated lifecycle expectation/state");
  registry.Bind(identity,new ExpectedBindingDescriptor(identity));string bound=port.DescribeCaptureForDiagnostics(other);
  Check(bound.Contains("exactReferenceBound=True")&&bound.Contains("niKeySameObject=True")&&bound.Contains("lookup=Found"),"actual bound descriptor not observed");
  Check(port.TryCapture(other,CommandScope.Building,out var target)&&target.Equals(identity.ToTarget(CommandScope.Building)),"diagnostic changed capture target");
  Check(lamp.View.NetId==192&&lamp.View.LifecycleRevision==2&&lamp.View.Family==1&&registry.CaptureSnapshot().Allocator.NextNetId==before.Allocator.NextNetId,"diagnostic changed identity or allocator");
  registry.RestoreSnapshot(registry.CaptureSnapshot());string restoring=port.DescribeCaptureForDiagnostics(other);Check(restoring.Contains("requiresRestore=True")&&restoring.Contains("lookup=Missing"),"restore-pending registry mistaken for bound");registry.BindAfterNativeRestore(identity,new ExpectedBindingDescriptor(identity));Check(port.DescribeCaptureForDiagnostics(other).Contains("requiresRestore=False"),"completed restore status lost");
  other.Destroyed=true;Check(port.DescribeCaptureForDiagnostics(other).Contains("objectLive=false"),"destroyed status lost");
  lamp.View=null;Check(port.DescribeCaptureForDiagnostics(lamp).Contains("niNet=unavailable"),"absent identity not explicit");
 }
}
""";
}
