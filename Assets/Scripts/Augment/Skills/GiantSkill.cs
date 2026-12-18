using UnityEngine;

// 플레이어 크기 증가.
public class GiantSkill : AugmentSkill
{
    // 크기 배율
    [SerializeField] private float scaleMultiplier = 1.5f;

    protected override void OnApply()
    {
        if (Player != null)
        {
            Player.transform.localScale *= scaleMultiplier;
        }
    }

    // 적용 배율 역산 · 원래 크기 복구
    protected override void OnRemove()
    {
        if (Player != null)
        {
            Player.transform.localScale /= scaleMultiplier;
        }
    }

    private void OnValidate()
    {
        scaleMultiplier = Mathf.Max(0.01f, scaleMultiplier);
    }
}
