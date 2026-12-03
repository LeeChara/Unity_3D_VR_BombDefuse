using UnityEngine;

/// <summary>
/// 방 소품 하나가 부딪힌 것을 <see cref="RoomProps"/>에 알린다. RoomProps가 시작할 때 소품마다 붙인다.
/// </summary>
[DisallowMultipleComponent]
public class PropImpact : MonoBehaviour
{
    public RoomProps Owner;
    public int Index;

    void OnCollisionEnter(Collision collision)
    {
        if (Owner != null)
            Owner.OnImpact(Index, collision);
    }
}
