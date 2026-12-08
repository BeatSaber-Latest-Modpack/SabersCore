// ReSharper disable InconsistentNaming
using UnityEngine;

/// <summary>
/// A sphere (or a capsule when <see cref="m_Height"/> is more than twice the radius) collider for <see cref="DynamicBone"/>.
/// </summary>
public class DynamicBoneCollider : DynamicBoneColliderBase
{
    public float m_Radius = 0.5f;
    public float m_Height = 0f;

    public override void Collide(ref Vector3 particlePosition, float particleRadius)
    {
        var radius = m_Radius * Mathf.Abs(transform.lossyScale.x);
        var halfLength = m_Height * 0.5f - m_Radius;
        Vector3 center;
        if (halfLength <= 0f)
        {
            center = transform.TransformPoint(m_Center);
        }
        else
        {
            var a = transform.TransformPoint(m_Center - LocalAxis * halfLength);
            var b = transform.TransformPoint(m_Center + LocalAxis * halfLength);
            center = ClosestPointOnSegment(a, b, particlePosition);
        }

        var offset = particlePosition - center;
        var distanceSq = offset.sqrMagnitude;
        if (m_Bound == Bound.Outside)
        {
            var limit = radius + particleRadius;
            if (distanceSq >= limit * limit || distanceSq <= 0f) return;
            particlePosition = center + offset * (limit / Mathf.Sqrt(distanceSq));
        }
        else
        {
            var limit = Mathf.Max(radius - particleRadius, 0f);
            if (distanceSq <= limit * limit) return;
            particlePosition = center + offset * (limit / Mathf.Sqrt(distanceSq));
        }
    }

    private static Vector3 ClosestPointOnSegment(Vector3 a, Vector3 b, Vector3 point)
    {
        var ab = b - a;
        var lengthSq = ab.sqrMagnitude;
        if (lengthSq <= 0f) return a;
        return a + ab * Mathf.Clamp01(Vector3.Dot(point - a, ab) / lengthSq);
    }
}
