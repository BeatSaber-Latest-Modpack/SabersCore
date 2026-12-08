# Legacy saber replacement shaders

URP shaders that SabersCore swaps in for legacy `.saber` materials whose shaders used `GrabPass`, which URP can't run:

- `SabersCore/LegacyDistortion`: the SF-style screen distortion shaders (Custom/Distortion, Custom/ScreenDisplacement 2018,
  Custom/SaberBlade2018, Custom/Marble, and the Urki variants).
- `SabersCore/LegacyLit`: BeatSaber/Uber, BeatSaber/Standard, BeatSaber/GlassRefraction, Purp1e/Fresnel, Surface Rain,
  Particles/Standard Unlit, and a fallback for any other GrabPass shader. Those shaders' drawing passes were
  built-in-pipeline only (ForwardBase), which URP never runs, so without a replacement they draw nothing.

`SabersCore/Models/Legacy/LegacyShaderReplacement.cs` maps the original material properties onto these.
The compiled bundle is embedded in SabersCore as `SabersCore/Resources/legacy-shaders.bundle`.

To rebuild (must use the game's Unity version, currently 6000.3.19f1), open this folder as a Unity project, or run:

    Unity.exe -batchmode -nographics -quit -projectPath <this folder> -executeMethod BuildShaderBundle.Run -out <dir>

then copy `<dir>/saberscore-legacy-shaders` over `SabersCore/Resources/legacy-shaders.bundle`.

To support another shader, dump what a saber's materials use (shader passes and LightMode tags, saved properties):

    Unity.exe -batchmode -nographics -quit -projectPath <this folder> -executeMethod DumpSaberMaterials.Run -in <.saber files...> -out <txt>

For a one-line-per-saber overview (shaders that can't draw in URP, animators, missing scripts), use
`-executeMethod DumpSaberMaterials.Summary` instead. Copy `CustomSaber/bin/Release/net472/CustomSaber.dll` into
`Assets/Plugins/` first, or every saber component shows up as a missing script.
