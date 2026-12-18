using System;
using System.Collections.Generic;

// 등급 가중치 80·19·1 · 일반과 희귀는 같은 추첨군
internal static class AugmentDraw
{
    public static List<AugmentSO> Fill(List<AugmentSO> pool, List<AugmentSO> result, int count,
        Func<int, int, int> random)
    {
        // 후보가 남은 등급 추첨 → 카드 가중치 추첨 → 중복 제외
        while (result.Count < count && pool.Count > 0)
        {
            int normal = pool.Exists(c => c.rarity <= RarityType.Rare) ? 80 : 0;
            int epic = pool.Exists(c => c.rarity == RarityType.Epic) ? 19 : 0;
            int legendary = pool.Exists(c => c.rarity == RarityType.Legendary) ? 1 : 0;
            int roll = random(0, normal + epic + legendary);
            var tier = roll < normal ? RarityType.Common : roll < normal + epic ? RarityType.Epic : RarityType.Legendary;
            var candidates = pool.FindAll(c => (c.rarity <= RarityType.Rare ? RarityType.Common : c.rarity) == tier);
            int weight = 0;
            foreach (var card in candidates) weight += card.weight;
            var selected = candidates[0];
            int draw = weight > 0 ? random(0, weight) : 0;
            foreach (var card in candidates)
            {
                draw -= card.weight;
                if (draw >= 0) continue;
                selected = card;
                break;
            }
            result.Add(selected);
            pool.Remove(selected);
        }
        return result;
    }
}
