using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// UI 실험 전용 · 플레이어·매니저·네트워크 없이 실행
public sealed class UIDesignLab : MonoBehaviour
{
    public GameObject[] pages;
    public Button[] tabs;
    public AugmentPanelUI offer;
    public List<AugmentSO> samples;
    public TMP_Text partyState;
    public CanvasGroup reveal;
    public Button[] skills;
    public Image[] cooldowns;
    public TMP_Text[] seconds;
    public Image health, mana, experience;
    public TMP_Text healthLabel, manaLabel, level;
    public Button damage, heal, gain, toggleSlot, toggleButton, showModal, dismiss;
    public Button[] slots;
    public GameObject tooltip, modal;
    public TMP_Text itemName;
    public string[] items;
    private int rank = 7;
    private Coroutine transition;

    private void Start()
    {
        for (int i = 0; i < tabs.Length; i++)
        {
            int page = i;
            tabs[i].onClick.AddListener(() => Open(page));
        }
        for (int i = 0; i < skills.Length; i++)
        {
            int slot = i;
            skills[i].onClick.AddListener(() => StartCoroutine(Cooldown(slot)));
        }
        for (int i = 0; i < slots.Length; i++)
        {
            int slot = i;
            slots[i].onClick.AddListener(() =>
            {
                tooltip.SetActive(!tooltip.activeSelf || itemName.text != items[slot]);
                itemName.text = items[slot];
            });
        }
        toggleSlot.onClick.AddListener(() =>
        {
            slots[0].interactable = !slots[0].interactable;
            slots[0].GetComponent<CanvasGroup>().alpha = slots[0].interactable ? 1 : .35f;
            tooltip.SetActive(false);
        });
        toggleButton.onClick.AddListener(() => showModal.interactable = !showModal.interactable);
        showModal.onClick.AddListener(() => modal.SetActive(true));
        dismiss.onClick.AddListener(() => modal.SetActive(false));
        damage.onClick.AddListener(() => SetMeter(health, healthLabel, -.2f));
        heal.onClick.AddListener(() =>
        {
            SetMeter(health, healthLabel, .2f);
            SetMeter(mana, manaLabel, .3f);
        });
        gain.onClick.AddListener(() =>
        {
            float next = experience.fillAmount + .25f;
            if (next >= 1) rank++;
            experience.fillAmount = next % 1;
            level.SetText("LV. {0}   /   {1}%", rank, Mathf.Round(experience.fillAmount * 100));
        });
        Open(0);
    }

    // 실험용 화면 전환 · 선택한 탭의 페이지 표시
    public void Open(int page)
    {
        if (transition != null) StopCoroutine(transition);
        transition = null;
        modal.SetActive(false);
        tooltip.SetActive(false);
        offer.Invalidate();
        for (int i = 0; i < pages.Length; i++)
            pages[i].SetActive(i == page);
        if (page != 0) return;
        reveal.alpha = 1;
        partyState.text = "유나   ·   선택 중";
        offer.ShowNetworkOffer(samples, _ =>
        {
            transition = StartCoroutine(WaitForParty());
            return true;
        });
    }

    private IEnumerator WaitForParty()
    {
        yield return new WaitForSecondsRealtime(.6f);
        offer.ShowObservedOffer(samples, "유나");
        yield return new WaitForSecondsRealtime(1.6f);
        partyState.text = "유나   ·   선택 완료";
        for (float t = 0; t < .4f; t += Time.unscaledDeltaTime)
        {
            reveal.alpha = 1 - t / .4f;
            yield return null;
        }
        transition = null;
        Open(1);
    }

    private static void SetMeter(Image fill, TMP_Text label, float delta)
    {
        fill.fillAmount = Mathf.Clamp01(fill.fillAmount + delta);
        label.SetText("{0} / 100", Mathf.Round(fill.fillAmount * 100));
    }

    // 스킬 슬롯 재사용 대기 연출 미리보기
    private IEnumerator Cooldown(int slot)
    {
        if (!skills[slot].interactable) yield break;
        skills[slot].interactable = false;
        SetMeter(mana, manaLabel, -.1f);
        float duration = 3 + slot;
        for (float t = duration; t > 0; t -= Time.unscaledDeltaTime)
        {
            cooldowns[slot].fillAmount = t / duration;
            seconds[slot].SetText("{0}", Mathf.Ceil(t));
            yield return null;
        }
        seconds[slot].text = "";
        cooldowns[slot].fillAmount = 0;
        skills[slot].interactable = true;
    }
}
