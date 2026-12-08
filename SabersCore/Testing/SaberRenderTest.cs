using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using SabersCore.Models;
using SabersCore.Models.Legacy;
using SabersCore.Services;
using SabersCore.Utilities.Common;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Zenject;
using Object = UnityEngine.Object;

namespace SabersCore.Testing;

/// <summary>
/// Developer tool: renders every saber file in a folder, one after another, and writes a screenshot and a report per
/// saber, plus an index.html contact sheet. Off unless the game is started with
/// <c>--saberscore-render-test[=&lt;folder&gt;]</c> (a folder inside CustomSabers, or an absolute path; default: all of CustomSabers).
/// Results go to UserData\SabersCore\RenderTest\&lt;folder name&gt;. Results are written as it goes, and a rerun
/// skips sabers already done; a saber that was being tested when the game crashed is recorded as "crashed".
/// </summary>
internal class SaberRenderTest : IInitializable
{
    private const string Argument = "--saberscore-render-test";
    private const int SaberLayer = 12;
    private const int ImageSize = 512;
    // Less than this fraction of the image changed by the saber counts as invisible
    private const float InvisibleCoverage = 0.002f;
    // How much longer to wait for a saber that looks invisible, in case it has an intro animation
    private const float LateLookSeconds = 2.5f;
    // Far below the menu, so nothing else is in front of the test camera
    private static readonly Vector3 RigPosition = new(0f, -500f, 0f);
    private static readonly Color LeftColor = new(0.78f, 0.09f, 0.09f);
    private static readonly Color RightColor = new(0.16f, 0.52f, 0.92f);
    private static readonly string[] UrpLightModes = ["", "SRPDefaultUnlit", "UniversalForward", "UniversalForwardOnly"];
    // Drawn by LegacyPassRenderer
    private static readonly string[] LegacyLightModes = ["ForwardBase", "Vertex"];

    private readonly ISabersLoader sabersLoader;
    private readonly DirectoryManager directoryManager;

    public SaberRenderTest(ISabersLoader sabersLoader, DirectoryManager directoryManager)
    {
        this.sabersLoader = sabersLoader;
        this.directoryManager = directoryManager;
    }

    public void Initialize()
    {
        var arg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith(Argument, StringComparison.OrdinalIgnoreCase));
        if (arg == null) return;
        var folderArg = arg.Length > Argument.Length + 1 ? arg.Substring(Argument.Length + 1).Trim('"') : string.Empty;
        var folder = string.IsNullOrEmpty(folderArg) ? directoryManager.CustomSabers
            : new DirectoryInfo(Path.IsPathRooted(folderArg) ? folderArg : Path.Combine(directoryManager.CustomSabers.FullName, folderArg));
        if (!folder.Exists)
        {
            Plugin.Log.Error($"Render test: folder {folder.FullName} does not exist");
            return;
        }
        var host = new GameObject("SabersCore Render Test").AddComponent<Runner>();
        Object.DontDestroyOnLoad(host.gameObject);
        host.StartCoroutine(Run(folder));
    }

    private class Runner : MonoBehaviour;

    private class Result
    {
        public string File = "";
        public string Name = "";
        public string Status = "";
        public string? Image;
        public float Coverage;
        public float Animated;
        public int Errors;
        public int GrabPassErrors;
        public List<string> ErrorSamples = [];
        public int MissingScripts;
        public int AnimatorsWithoutController;
        public List<string> ReplacedShaders = [];
        public List<string> ForwardBaseShaders = [];
        public List<string> UndrawableShaders = [];
        public List<string> ShaderDetails = [];
        public List<string> Flags = [];
        public double Seconds;
        // Only visible after an intro animation; the screenshot is from then
        public bool AppearsLate;
    }

    private IEnumerator Run(DirectoryInfo folder)
    {
        // Let the game finish starting up and reach the menu
        while (!SceneManager.GetSceneByName("MainMenu").isLoaded) yield return null;
        yield return new WaitForSeconds(5f);

        var outDir = Directory.CreateDirectory(Path.Combine(directoryManager.UserData.FullName, "RenderTest", folder.Name));
        var imageDir = outDir.CreateSubdirectory("images");
        var resultsPath = Path.Combine(outDir.FullName, "results.jsonl");
        var progressPath = Path.Combine(outDir.FullName, "in-progress.txt");

        // A power cut or hard reset can leave a half-written last line or a NUL-filled tail; drop those
        var results = File.Exists(resultsPath)
            ? File.ReadAllLines(resultsPath).Select(l => l.Trim('\0', ' ', '\r', '\t')).Where(l => l.Length > 0).Select(TryParseResult).OfType<Result>().ToList()
            : [];
        var done = new HashSet<string>(results.Select(r => r.File), StringComparer.OrdinalIgnoreCase);

        // A saber that was in progress when the game last stopped is assumed to have crashed it
        if (File.Exists(progressPath))
        {
            var crashed = File.ReadAllText(progressPath).Trim('\0', ' ', '\r', '\n', '\t');
            if (crashed.Length > 0 && done.Add(crashed))
            {
                var crashResult = new Result { File = crashed, Name = Path.GetFileNameWithoutExtension(crashed), Status = "crashed", Flags = ["crashed"] };
                results.Add(crashResult);
                File.AppendAllText(resultsPath, JsonConvert.SerializeObject(crashResult) + "\n");
            }
        }

        var files = folder.EnumerateFiles("*.*", SearchOption.AllDirectories)
            .Where(f => f.Extension is ".saber" or ".saber2")
            .OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var todo = files.Where(f => !done.Contains(RelativePath(folder, f))).ToList();
        Plugin.Log.Notice($"Render test: {files.Count} saber files in {folder.FullName}, {todo.Count} to test; output in {outDir.FullName}");

        var rig = CreateRig(out var camera, out var renderTexture);
        // The empty rig as the camera sees it, to measure each saber against. Wait until the camera has
        // rendered it: captured straight away, the texture is still blank and every saber looks visible
        for (int i = 0; i < 3; i++) yield return new WaitForEndOfFrame();
        var reference = Capture(renderTexture);

        var log = new LogCollector();
        Application.logMessageReceivedThreaded += log.OnLog;
        try
        {
            for (int i = 0; i < todo.Count; i++)
            {
                var file = todo[i];
                var relative = RelativePath(folder, file);
                File.WriteAllText(progressPath, relative);
                var result = new Result { File = relative, Name = Path.GetFileNameWithoutExtension(file.Name) };
                var started = DateTime.UtcNow;
                log.Start();

                yield return TestSaber(file, result, rig.transform, renderTexture, reference, imageDir, Path.GetFileName(relative));

                log.Stop(result);
                result.Seconds = Math.Round((DateTime.UtcNow - started).TotalSeconds, 2);
                Classify(result);
                results.Add(result);
                File.AppendAllText(resultsPath, JsonConvert.SerializeObject(result) + "\n");
                File.WriteAllText(progressPath, string.Empty);

                if ((i + 1) % 25 == 0)
                {
                    Plugin.Log.Notice($"Render test: {i + 1}/{todo.Count}");
                    WriteIndex(outDir, results);
                    yield return Resources.UnloadUnusedAssets();
                    GC.Collect();
                }
            }
        }
        finally
        {
            Application.logMessageReceivedThreaded -= log.OnLog;
            File.Delete(progressPath);
            Object.Destroy(rig);
            renderTexture.Release();
            Object.Destroy(renderTexture);
            Object.Destroy(reference);
        }

        WriteIndex(outDir, results);
        Plugin.Log.Notice($"Render test finished: {Path.Combine(outDir.FullName, "index.html")}");
    }

    private IEnumerator TestSaber(FileInfo file, Result result, Transform rig, RenderTexture renderTexture, Texture2D reference, DirectoryInfo imageDir, string imageBase)
    {
        var saberFile = new SaberFileInfo(file, SaberHashing.GetSaberHash(file), file.CreationTimeUtc);
        var task = sabersLoader.GetSaberData(saberFile, keepSaberInstance: false, CancellationToken.None);
        while (!task.IsCompleted) yield return null;
        if (task.IsFaulted || task.Result is not CustomSaberData { Prefab: { } prefab } data)
        {
            result.Status = task.IsFaulted ? $"load exception: {task.Exception?.GetBaseException().Message}" : $"load failed: {task.Result.Metadata.LoaderError}";
            if (task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) task.Result.Dispose();
            yield break;
        }
        if (!string.IsNullOrWhiteSpace(data.Metadata.Descriptor.SaberName.FullName)) result.Name = data.Metadata.Descriptor.SaberName.FullName;

        SaberInstanceSet? set = null;
        Texture2D? first = null, second = null;
        try
        {
            try
            {
                set = prefab.Instantiate();
            }
            catch (Exception ex)
            {
                result.Status = $"instantiate exception: {ex.Message}";
            }
            if (set != null)
            {
                Place(set.LeftSaber, rig, -0.18f, LeftColor);
                Place(set.RightSaber, rig, 0.18f, RightColor);
                Inspect(set.LeftSaber, result);
                Inspect(set.RightSaber, result);
            }
        }
        finally
        {
            if (set == null) data.Dispose();
        }
        if (set == null) yield break;

        // Two frames apart in time: one to look at, one to tell whether anything animates
        yield return new WaitForSeconds(0.4f);
        yield return new WaitForEndOfFrame();
        first = Capture(renderTexture);
        yield return new WaitForSeconds(0.8f);
        yield return new WaitForEndOfFrame();
        second = Capture(renderTexture);

        result.Coverage = Difference(reference, first);
        result.Animated = Difference(first, second);
        var shown = first;
        Texture2D? late = null;

        // Some sabers play an intro animation (scaling up from nothing, switching renderers on, a blade shooting
        // out and back) and only look like themselves after a second or two. Look again before calling one invisible
        if (result.Coverage < InvisibleCoverage)
        {
            var laterCoverage = Difference(reference, second);
            var later = second;
            if (laterCoverage < InvisibleCoverage)
            {
                yield return new WaitForSeconds(LateLookSeconds);
                yield return new WaitForEndOfFrame();
                late = Capture(renderTexture);
                laterCoverage = Difference(reference, late);
                later = late;
            }
            if (laterCoverage >= InvisibleCoverage)
            {
                result.Coverage = laterCoverage;
                result.AppearsLate = true;
                shown = later;
            }
        }

        var imageName = SafeFileName(imageBase) + ".png";
        File.WriteAllBytes(Path.Combine(imageDir.FullName, imageName), shown.EncodeToPNG());
        result.Image = "images/" + imageName;
        result.Status = "ok";

        Object.Destroy(first);
        Object.Destroy(second);
        if (late != null) Object.Destroy(late);
        set.Dispose();
        data.Dispose();
    }

    private static void Place(ISaber? saber, Transform rig, float x, Color color)
    {
        if (saber == null) return;
        saber.SetParent(rig);
        // Sabers point along +z; stand them up, handle at the bottom
        saber.GameObject.transform.localPosition = new Vector3(x, 0f, 0f);
        saber.GameObject.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        saber.SetSpecificColor(color);
        saber.GameObject.SetActive(true);
    }

    private static void Inspect(ISaber? saber, Result result)
    {
        if (saber == null) return;
        var components = saber.GameObject.GetComponentsInChildren<Component>(true);
        result.MissingScripts += components.Count(c => c == null);
        result.AnimatorsWithoutController += saber.GameObject.GetComponentsInChildren<Animator>(true).Count(a => a.runtimeAnimatorController == null);

        foreach (var renderer in saber.GameObject.GetComponentsInChildren<Renderer>(true))
        {
            foreach (var material in renderer.sharedMaterials)
            {
                if (material == null || material.shader == null) continue;
                var name = material.shader.name;
                if (name.StartsWith("SabersCore/"))
                {
                    AddUnique(result.ReplacedShaders, material.name.Contains("(URP") ? material.name.Substring(material.name.IndexOf("(URP", StringComparison.Ordinal)) : name);
                    continue;
                }
                var drawsInUrp = false;
                var legacyPass = false;
                var passes = new List<string>();
                for (int p = 0; p < material.passCount; p++)
                {
                    var passName = material.GetPassName(p);
                    var lightMode = material.shader.FindPassTagValue(p, new ShaderTagId("LightMode")).name ?? string.Empty;
                    passes.Add($"'{passName}' {lightMode}");
                    if (string.IsNullOrEmpty(passName)) continue; // GrabPass
                    if (UrpLightModes.Any(l => string.Equals(l, lightMode, StringComparison.OrdinalIgnoreCase))) drawsInUrp = true;
                    else if (LegacyLightModes.Any(l => string.Equals(l, lightMode, StringComparison.OrdinalIgnoreCase))) legacyPass = true;
                }
                if (!drawsInUrp && legacyPass) AddUnique(result.ForwardBaseShaders, name);
                else if (!drawsInUrp)
                {
                    AddUnique(result.UndrawableShaders, name);
                    // Why it can't draw, for looking into it
                    AddUnique(result.ShaderDetails, $"{name}: supported {material.shader.isSupported}, {material.passCount} passes [{string.Join(", ", passes)}]");
                }
            }
        }
    }

    private static void Classify(Result result)
    {
        if (result.Status != "ok")
        {
            if (result.Flags.Count == 0) result.Flags.Add("load failed");
            return;
        }
        if (result.Coverage < InvisibleCoverage) result.Flags.Add("invisible");
        if (result.GrabPassErrors > 0) result.Flags.Add("grabpass errors");
        if (result.Errors > result.GrabPassErrors) result.Flags.Add("errors");
        if (result.UndrawableShaders.Count > 0) result.Flags.Add("undrawable shader");
        if (result.MissingScripts > 0) result.Flags.Add("missing scripts");
    }

    private static GameObject CreateRig(out Camera camera, out RenderTexture renderTexture)
    {
        var rig = new GameObject("SabersCore Render Test Rig");
        rig.transform.position = RigPosition;
        Object.DontDestroyOnLoad(rig);

        // An opaque checkerboard behind the sabers, so see-through and distortion effects show
        var backdrop = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(backdrop.GetComponent<Collider>());
        backdrop.name = "Backdrop";
        backdrop.layer = SaberLayer;
        backdrop.transform.SetParent(rig.transform, false);
        backdrop.transform.localPosition = new Vector3(0f, 0.5f, 0.8f);
        backdrop.transform.localScale = new Vector3(3f, 3f, 1f);
        var backdropMaterial = LegacyShaderReplacement.CreateUnlitTextureMaterial(CreateChecker());
        if (backdropMaterial != null) backdrop.GetComponent<MeshRenderer>().sharedMaterial = backdropMaterial;

        renderTexture = new RenderTexture(ImageSize, ImageSize, 24, RenderTextureFormat.ARGB32) { name = "SabersCore Render Test", antiAliasing = 4 };
        renderTexture.Create();

        var cameraObject = new GameObject("Camera");
        cameraObject.transform.SetParent(rig.transform, false);
        cameraObject.transform.localPosition = new Vector3(0.55f, 0.75f, -1.45f);
        cameraObject.transform.LookAt(rig.transform.TransformPoint(new Vector3(0f, 0.5f, 0f)));
        camera = cameraObject.AddComponent<Camera>();
        camera.fieldOfView = 40f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 5f;
        camera.cullingMask = 1 << SaberLayer;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.08f, 0.08f, 0.1f, 0f);
        camera.targetTexture = renderTexture;
        camera.depth = -100f;
        camera.stereoTargetEye = StereoTargetEyeMask.None;
        var urpData = camera.GetUniversalAdditionalCameraData();
        urpData.requiresColorOption = CameraOverrideOption.On;
        urpData.requiresDepthOption = CameraOverrideOption.On;
        urpData.renderPostProcessing = false;
        return rig;
    }

    private static Texture2D CreateChecker()
    {
        const int size = 256, cell = 32;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            pixels[y * size + x] = ((x / cell) + (y / cell)) % 2 == 0 ? new Color32(70, 70, 76, 255) : new Color32(40, 40, 46, 255);
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    private static Texture2D Capture(RenderTexture renderTexture)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = renderTexture;
        var texture = new Texture2D(renderTexture.width, renderTexture.height, TextureFormat.RGBA32, false);
        texture.ReadPixels(new Rect(0, 0, renderTexture.width, renderTexture.height), 0, 0);
        texture.Apply();
        RenderTexture.active = previous;
        // Alpha carries the game's bloom amount; make the screenshot opaque
        var pixels = texture.GetPixels32();
        for (int i = 0; i < pixels.Length; i++) pixels[i].a = 255;
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    /// <returns>The fraction of pixels that differ noticeably</returns>
    private static float Difference(Texture2D a, Texture2D b)
    {
        var pa = a.GetPixels32();
        var pb = b.GetPixels32();
        int changed = 0;
        for (int i = 0; i < pa.Length; i++)
        {
            int d = Math.Max(Math.Abs(pa[i].r - pb[i].r), Math.Max(Math.Abs(pa[i].g - pb[i].g), Math.Abs(pa[i].b - pb[i].b)));
            if (d > 10) changed++;
        }
        return (float)Math.Round((double)changed / pa.Length, 4);
    }

    private static Result? TryParseResult(string line)
    {
        try
        {
            return JsonConvert.DeserializeObject<Result>(line);
        }
        catch (JsonException)
        {
            Plugin.Log.Warn($"Render test: skipping unreadable line in results.jsonl: {(line.Length > 80 ? line.Substring(0, 80) : line)}");
            return null;
        }
    }

    private static string RelativePath(DirectoryInfo folder, FileInfo file) =>
        file.FullName.Substring(folder.FullName.TrimEnd('\\', '/').Length + 1);

    private static string SafeFileName(string name) =>
        Path.GetInvalidFileNameChars().Aggregate(name, (current, c) => current.Replace(c, '_'));

    private static void AddUnique(List<string> list, string value)
    {
        if (!list.Contains(value)) list.Add(value);
    }

    private class LogCollector
    {
        private readonly object gate = new();
        private bool active;
        private int errors;
        private int grabPassErrors;
        private readonly List<string> samples = [];

        public void Start()
        {
            lock (gate) { active = true; errors = 0; grabPassErrors = 0; samples.Clear(); }
        }

        public void Stop(Result result)
        {
            lock (gate)
            {
                active = false;
                result.Errors = errors;
                result.GrabPassErrors = grabPassErrors;
                result.ErrorSamples = samples.ToList();
            }
        }

        public void OnLog(string message, string stackTrace, LogType type)
        {
            if (type is not (LogType.Error or LogType.Exception or LogType.Assert)) return;
            lock (gate)
            {
                if (!active) return;
                errors++;
                if (message.Contains("GrabPass")) grabPassErrors++;
                var line = message.Split('\n')[0];
                if (line.Length > 200) line = line.Substring(0, 200);
                if (samples.Count < 4 && !samples.Contains(line)) samples.Add(line);
            }
        }
    }

    private static void WriteIndex(DirectoryInfo outDir, List<Result> results)
    {
        var json = JsonConvert.SerializeObject(results).Replace("</", "<\\/");
        var html = new StringBuilder();
        html.Append("""
<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><title>SabersCore render test</title>
<style>
body{font-family:system-ui,sans-serif;background:#16161a;color:#ddd;margin:16px}
.bar{position:sticky;top:0;background:#16161a;padding:8px 0;z-index:1}
.bar button{background:#2a2a32;color:#ddd;border:1px solid #444;border-radius:4px;padding:4px 10px;margin:2px;cursor:pointer}
.bar button.on{background:#4a5bd0;border-color:#4a5bd0}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(220px,1fr));gap:12px}
.card{background:#1f1f26;border-radius:6px;padding:8px;font-size:12px;overflow-wrap:anywhere}
.card img{width:100%;border-radius:4px;background:#000}
.name{font-weight:600;font-size:13px;margin:4px 0}
.flag{display:inline-block;background:#7a2a2a;border-radius:3px;padding:1px 5px;margin:1px}
.flag.missing{background:#6a5520}
.dim{color:#999}
</style></head><body>
<div class="bar"><span id="count"></span> <span id="filters"></span>
<input id="q" placeholder="search" style="margin-left:8px"></div>
<div class="grid" id="grid"></div>
<script>
const results =
""");
        html.Append(json);
        html.Append("""
;
const flags = ["all", "problems", ...new Set(results.flatMap(r => r.Flags))];
let current = "problems";
const esc = s => String(s).replace(/[&<>"]/g, c => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;"}[c]));
function render() {
  const q = document.getElementById("q").value.toLowerCase();
  const shown = results
    .filter(r => current === "all" || (current === "problems" ? r.Flags.length > 0 : r.Flags.includes(current)))
    .filter(r => !q || (r.Name + " " + r.File).toLowerCase().includes(q))
    .sort((a, b) => b.Flags.length - a.Flags.length || a.Name.localeCompare(b.Name));
  document.getElementById("count").textContent = `${shown.length} of ${results.length} sabers`;
  document.getElementById("filters").innerHTML = flags.map(f =>
    `<button class="${f === current ? "on" : ""}" onclick="current='${f}';render()">${esc(f)} (${f === "all" ? results.length : f === "problems" ? results.filter(r => r.Flags.length).length : results.filter(r => r.Flags.includes(f)).length})</button>`).join("");
  document.getElementById("grid").innerHTML = shown.map(r => `<div class="card">
    ${r.Image ? `<img loading="lazy" src="${esc(r.Image)}">` : ""}
    <div class="name">${esc(r.Name)}</div><div class="dim">${esc(r.File)}</div>
    <div>${r.Flags.map(f => `<span class="flag ${f === "missing scripts" ? "missing" : ""}">${esc(f)}</span>`).join("")}</div>
    <div class="dim">${esc(r.Status)} · coverage ${(r.Coverage * 100).toFixed(1)}% · animates ${(r.Animated * 100).toFixed(1)}% · ${r.Seconds}s</div>
    ${r.Errors ? `<div>errors: ${r.Errors} (GrabPass ${r.GrabPassErrors})<br><span class="dim">${r.ErrorSamples.map(esc).join("<br>")}</span></div>` : ""}
    ${r.MissingScripts ? `<div>missing scripts: ${r.MissingScripts}${r.AnimatorsWithoutController ? `, animators without controller: ${r.AnimatorsWithoutController}` : ""}</div>` : ""}
    ${r.UndrawableShaders.length ? `<div>can't draw: ${r.UndrawableShaders.map(esc).join(", ")}</div>` : ""}
    ${(r.ShaderDetails || []).length ? `<div class="dim">${r.ShaderDetails.map(esc).join("<br>")}</div>` : ""}
    ${r.ForwardBaseShaders.length ? `<div class="dim">drawn via legacy passes: ${r.ForwardBaseShaders.map(esc).join(", ")}</div>` : ""}
    ${r.AppearsLate ? `<div class="dim">appears after an intro animation (screenshot taken later)</div>` : ""}
    ${r.ReplacedShaders.length ? `<div class="dim">replaced:${r.ReplacedShaders.map(esc).join(", ")}</div>` : ""}
  </div>`).join("");
}
document.getElementById("q").oninput = render;
render();
</script></body></html>
""");
        File.WriteAllText(Path.Combine(outDir.FullName, "index.html"), html.ToString());
    }
}
