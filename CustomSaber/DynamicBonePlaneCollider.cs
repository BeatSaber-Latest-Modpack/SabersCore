// ReSharper disable InconsistentNaming
using UnityEngine;

/// <summary>
/// A plane collider for <see cref="DynamicBone"/>: through <see cref="DynamicBoneColliderBase.m_Center"/>, facing
/// along <see cref="DynamicBoneColliderBase.m_Direction"/>. Outside keeps particles on the side the normal points to.
/// </summary>
public class DynamicBonePlaneCollider : DynamicBoneColliderBase
{
    public override void Collide(ref Vector3 particlePosition, float particleRadius)
    {
        var normal = transform.TransformDirection(LocalAxis).normalized;
        var point = transform.TransformPoint(m_Center);
        var distance = Vector3.Dot(particlePosition - point, normal);
        if (m_Bound == Bound.Outside)
        {
            if (distance < particleRadius) particlePosition += normal * (particleRadius - distance);
        }
        else
        {
            if (distance > -particleRadius) particlePosition -= normal * (distance + particleRadius);
        }
    }
}
