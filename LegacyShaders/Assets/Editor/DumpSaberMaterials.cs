using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Dev tool: dumps the materials of legacy .saber files (shaders, passes, saved properties).
// Unity.exe -batchmode -nographics -quit -projectPath <this folder> -executeMethod DumpSaberMaterials.Run -in <saber files...> -out <txt>
public static class DumpSaberMaterials
{
    public static void Run()
    {
        var args = System.Environment.GetCommandLineArgs();
        var output = args[System.Array.IndexOf(args, "-out") + 1];
        var inputs = args.SkipWhile(a => a != "-in").Skip(1).TakeWhile(a => !a.StartsWith("-")).ToArray();
        var sb = new StringBuilder();
        foreach (var file in inputs)
        {
            sb.AppendLine($"######## {Path.GetFileName(file)}");
            var bundle = AssetBundle.LoadFromFile(file);
            if (bundle == null) { sb.AppendLine("  bundle failed to load"); continue; }
            var prefab = bundle.LoadAsset<GameObject>("_CustomSaber");
            if (prefab == null) { sb.AppendLine("  no _CustomSaber"); bundle.Unload(true); continue; }
            var seen = new System.Collections.Generic.HashSet<Material>();
            foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in renderer.sharedMaterials)
                {
                    if (m == null) continue;
                    var first = seen.Add(m);
                    sb.AppendLine($"== {HierarchyPath(renderer.transform)} [{renderer.GetType().Name}, active={renderer.gameObject.activeInHierarchy}, enabled={renderer.enabled}] -> '{m.name}'{(first ? "" : " (see above)")}");
                    if (first) DumpMaterial(sb, m);
                }
            }
            bundle.Unload(true);
        }
        File.WriteAllText(output, sb.ToString());
    }

    // LightModes URP draws; anything else (ForwardBase, Vertex...) is built-in-pipeline only
    private static readonly string[] UrpLightModes = { "", "SRPDefaultUnlit", "UniversalForward", "UniversalForwardOnly" };

    /// <summary>
    /// One line per saber: shaders that can't draw in URP (no GrabPass needed), animation components, script components.
    /// Unity.exe ... -executeMethod DumpSaberMaterials.Summary -in <saber files...> -out <txt>
    /// </summary>
    public static void Summary()
    {
        var args = System.Environment.GetCommandLineArgs();
        var output = args[System.Array.IndexOf(args, "-out") + 1];
        var inputs = args.SkipWhile(a => a != "-in").Skip(1).TakeWhile(a => !a.StartsWith("-")).ToArray();
        var sb = new StringBuilder();
        foreach (var file in inputs)
        {
            sb.AppendLine($"######## {Path.GetFileName(file)}");
            var bundle = AssetBundle.LoadFromFile(file);
            if (bundle == null) { sb.AppendLine("  bundle failed to load"); continue; }
            var prefab = bundle.LoadAsset<GameObject>("_CustomSaber");
            if (prefab == null) { sb.AppendLine("  no _CustomSaber"); bundle.Unload(true); continue; }

            var shaders = new System.Collections.Generic.Dictionary<string, string>();
            foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in renderer.sharedMaterials)
                {
                    if (m == null || m.shader == null) continue;
                    var s = m.shader;
                    var hasGrab = false;
                    var drawsInUrp = false;
                    for (int i = 0; i < m.passCount; i++)
                    {
                        var name = m.GetPassName(i);
                        var light = s.FindPassTagValue(0, i, new ShaderTagId("LightMode")).name;
                        if (string.IsNullOrEmpty(name)) { hasGrab = true; continue; }
                        if (UrpLightModes.Any(l => string.Equals(l, light, System.StringComparison.OrdinalIgnoreCase))) drawsInUrp = true;
                    }
                    var status = drawsInUrp ? "ok" : hasGrab ? "GRAB+NODRAW" : "NODRAW";
                    var key = $"{s.name}";
                    var entry = $"{status} [{renderer.GetType().Name}] kw=[{string.Join(" ", m.shaderKeywords)}]";
                    if (!shaders.ContainsKey(key)) shaders[key] = entry + $" e.g. '{m.name}' on {renderer.name}";
                }
            }
            foreach (var kv in shaders.OrderBy(k => k.Value.StartsWith("ok")))
                sb.AppendLine($"  shader {kv.Key}: {kv.Value}");

            var components = prefab.GetComponentsInChildren<Component>(true);
            var missing = components.Count(c => c == null);
            if (missing > 0) sb.AppendLine($"  MISSING SCRIPTS: {missing}");
            foreach (var group in components.Where(c => c != null && c is not Transform && c is not Renderer && c is not MeshFilter)
                         .GroupBy(c => c.GetType().FullName))
                sb.AppendLine($"  component {group.Key} x{group.Count()}");
            foreach (var animator in prefab.GetComponentsInChildren<Animator>(true))
                sb.AppendLine($"  animator on {animator.name}: controller={(animator.runtimeAnimatorController != null ? animator.runtimeAnimatorController.name : "none")} clips={(animator.runtimeAnimatorController != null ? string.Join(",", animator.runtimeAnimatorController.animationClips.Select(c => c.name)) : "")}");
            foreach (var animation in prefab.GetComponentsInChildren<Animation>(true))
                sb.AppendLine($"  animation on {animation.name}: clip={(animation.clip != null ? animation.clip.name : "none")} playAutomatically={animation.playAutomatically}");
            bundle.Unload(true);
        }
        File.WriteAllText(output, sb.ToString());
    }

    private static string HierarchyPath(Transform t) => t.parent == null ? t.name : HierarchyPath(t.parent) + "/" + t.name;

    private static void DumpMaterial(StringBuilder sb, Material m)
    {
        var s = m.shader;
        sb.AppendLine($"   shader '{s.name}' queue={m.renderQueue} keywords=[{string.Join(" ", m.shaderKeywords)}] supported={s.isSupported}");
        sb.AppendLine($"   subshaders={s.subshaderCount}");
        for (int ss = 0; ss < s.subshaderCount; ss++)
        {
            for (int p = 0; p < s.GetPassCountInSubshader(ss); p++)
            {
                var light = s.FindPassTagValue(ss, p, new ShaderTagId("LightMode")).name;
                sb.AppendLine($"     ss{ss} pass{p} LightMode='{light}'");
            }
        }
        for (int i = 0; i < m.passCount; i++) sb.AppendLine($"     active pass{i} name='{m.GetPassName(i)}'");
        sb.AppendLine("   shader props: " + string.Join(", ", Enumerable.Range(0, s.GetPropertyCount()).Select(i => $"{s.GetPropertyName(i)}:{s.GetPropertyType(i)}")));
        var so = new SerializedObject(m);
        var saved = so.FindProperty("m_SavedProperties");
        foreach (var group in new[] { "m_TexEnvs", "m_Floats", "m_Colors" })
        {
            var arr = saved.FindPropertyRelative(group);
            for (int i = 0; i < arr.arraySize; i++)
            {
                var e = arr.GetArrayElementAtIndex(i);
                var name = e.FindPropertyRelative("first").stringValue;
                var v = e.FindPropertyRelative("second");
                string value = group switch
                {
                    "m_TexEnvs" => $"{(v.FindPropertyRelative("m_Texture").objectReferenceValue is Texture tex ? $"{tex.name} {tex.width}x{tex.height}" : "none")} scale={v.FindPropertyRelative("m_Scale").vector2Value} offset={v.FindPropertyRelative("m_Offset").vector2Value}",
                    "m_Floats" => v.floatValue.ToString("G4"),
                    _ => v.colorValue.ToString()
                };
                sb.AppendLine($"     {name} = {value}");
            }
        }
    }
}
