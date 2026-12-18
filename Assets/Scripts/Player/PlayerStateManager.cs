using System;
using UnityEngine;

public class PlayerStateManager : MonoBehaviour
{
    // 사망 진입 1회 통지 · 경기 종료 처리 연결
    public event Action OnDead;
    // 쓰러진 상태에서 부활하는 순간 한 번 울리는 이벤트
    public event Action OnRevived;

    [SerializeField]
    private PlayerState currentState = PlayerState.Idle;

    public PlayerState CurrentState => currentState;

    // 사망 중 전환 금지 · 동일 상태 이벤트 중복 방지
    public void ChangeState(PlayerState newState)
    {
        if (currentState == PlayerState.Dead)
        {
            return;
        }

        if (currentState == newState)
        {
            return;
        }

        currentState = newState;

        if (newState == PlayerState.Dead)
        {
            OnDead?.Invoke();
        }
    }

    // Dead에서 나가는 유일한 경로. 부활은 PlayerHealth.Revive만 호출한다.
    public void Revive()
    {
        if (currentState != PlayerState.Dead)
        {
            return;
        }

        currentState = PlayerState.Idle;
        OnRevived?.Invoke();
    }
}
