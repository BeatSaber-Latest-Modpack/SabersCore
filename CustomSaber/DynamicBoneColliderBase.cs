// ReSharper disable InconsistentNaming
using UnityEngine;

/// <summary>
/// Base of the colliders that push <see cref="DynamicBone"/> particles out (or keep them in).
/// Field names match the DynamicBone components saved in legacy .saber files, so their settings load.
/// </summary>
public abstract class DynamicBoneColliderBase : MonoBehaviour
{
    public enum Direction { X, Y, Z }

    public enum Bound { Outside, Inside }

    public Direction m_Direction = Direction.Y;
    public Vector3 m_Center = Vector3.zero;
    public Bound m_Bound = Bound.Outside;

    /// <summary>
    /// Moves a particle of the given world radius so that it satisfies this collider.
    /// </summary>
    public abstract void Collide(ref Vector3 particlePosition, float particleRadius);

    protected Vector3 LocalAxis => m_Direction switch
    {
        Direction.X => Vector3.right,
        Direction.Y => Vector3.up,
        _ => Vector3.forward
    };
}
