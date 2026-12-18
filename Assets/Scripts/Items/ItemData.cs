using System;
using UnityEngine;

public enum ItemType
{ 
    Equipment,
    Consumable
}

public enum ItemRarity 
{
    Common,
    Rare,
    Epic,
    Legendary
}

// 아이템 원본 데이터 · 표시 정보·등급·능력치
[CreateAssetMenu(fileName = "New Item Data", menuName = "Game/Item Data")]
public class ItemData : ScriptableObject
{
    [Header("Info")]
    [SerializeField] private string itemName;
    [SerializeField] private string itemDescription;
    [SerializeField] private ItemType itemType;
    [SerializeField] private ItemRarity rarity;
    [SerializeField] private Sprite itemIcon;
    [SerializeField] private GameObject itemPrefab;

    [Header("Stats")]
    [SerializeField] private float bonusAttackDamage;
    [SerializeField] private int hpRecoveryAmount;

    public string ItemName => itemName;
    public string ItemDescription => itemDescription;
    public ItemType ItemType => itemType;
    public ItemRarity Rarity => rarity;
    public Sprite ItemIcon => itemIcon;
    public GameObject ItemPrefab => itemPrefab;
    public float BonusAttackDamage => bonusAttackDamage;
    public float HpRecoveryAmount => hpRecoveryAmount;

}
