using System.Linq;
using UnityEngine;

namespace SabersCore.Utilities.Common;

/// <summary>
/// Makes the particles of a saber follow the length and width it's given. By default, particle systems only use the scale of their own
/// transform, so they would keep their size while the rest of the saber changes.
/// </summary>
internal static class ParticleScaling
{
    private const float MinScale = 1e-5f;

    /// <summary>
    /// Changes the particle systems below the root to use the scale of the whole hierarchy, without changing how they currently look.
    /// </summary>
    public static void FollowScaleOf(GameObject root)
    {
        var rootTransform = root.transform;

        var systems = root.GetComponentsInChildren<ParticleSystem>(true)
            .Where(system => system.transform != rootTransform && system.main.scalingMode != ParticleSystemScalingMode.Hierarchy)
            .Select(system => (system, scale: system.main.scalingMode == ParticleSystemScalingMode.Local ? system.transform.localScale : Vector3.one))
            .ToArray();

        foreach (var (system, scale) in systems)
        {
            var current = GetScaleRelativeTo(rootTransform, system.transform);
            if (current.x < MinScale || current.y < MinScale || current.z < MinScale) continue;

            var main = system.main;

            if (main.scalingMode == ParticleSystemScalingMode.Shape)
            {
                var shape = system.shape;
                shape.scale = Vector3.Scale(shape.scale, current);
                shape.position = Vector3.Scale(shape.position, current);
            }

            main.scalingMode = ParticleSystemScalingMode.Hierarchy;

            var change = new Vector3(Mathf.Abs(scale.x) / current.x, Mathf.Abs(scale.y) / current.y, Mathf.Abs(scale.z) / current.z);
            if ((change - Vector3.one).sqrMagnitude > 1e-6f) ScaleWithoutChildren(system.transform, change);
        }
    }

    /// <summary>
    /// The scale of a transform along its own axes, leaving out the scale of the root.
    /// </summary>
    private static Vector3 GetScaleRelativeTo(Transform root, Transform transform)
    {
        var matrix = Matrix4x4.identity;
        for (var t = transform; t != root; t = t.parent) matrix = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * matrix;
        return new(matrix.GetColumn(0).magnitude, matrix.GetColumn(1).magnitude, matrix.GetColumn(2).magnitude);
    }

    private static void ScaleWithoutChildren(Transform transform, Vector3 change)
    {
        transform.localScale = Vector3.Scale(transform.localScale, change);
        var inverse = new Vector3(1f / change.x, 1f / change.y, 1f / change.z);

        foreach (Transform child in transform)
        {
            child.localPosition = Vector3.Scale(child.localPosition, inverse);
            child.localScale = Vector3.Scale(child.localScale, inverse);
        }
    }
}
