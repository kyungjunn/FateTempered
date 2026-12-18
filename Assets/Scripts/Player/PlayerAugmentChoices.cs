using System;
using System.Collections.Generic;

// 개인별 증강 선택권 · 현재 선택지 포함 대기 수량
public sealed class PlayerAugmentChoices
{
    public int Ticket { get; private set; }
    public List<AugmentSO> Options { get; private set; } = new();
    public event Action Changed;
    private int pending;
    private int serial;
    private bool applying;
    private Func<List<AugmentSO>> draw;

    public void Grant(int count, Func<List<AugmentSO>> drawOptions)
    {
        if (count <= 0) return;
        draw = drawOptions;
        pending += count;
        if (Ticket == 0) Advance();
    }

    // 중복 입력 차단 · 적용 성공 후에만 선택권 소비
    public bool TryApply(int ticket, AugmentSO card, Func<bool> apply)
    {
        if (applying || ticket == 0 || ticket != Ticket || !Options.Contains(card)) return false;
        applying = true;
        try
        {
            if (!apply()) return false;
        }
        finally
        {
            applying = false;
        }
        return Consume(ticket);
    }

    public bool Consume(int ticket)
    {
        if (applying || ticket == 0 || ticket != Ticket) return false;
        pending--;
        Advance();
        return true;
    }

    public void Refresh(int ticket, List<AugmentSO> options)
    {
        if (ticket != 0 && Ticket == ticket) Options = options;
    }

    internal void Clear()
    {
        pending = 0;
        draw = null;
        Ticket = 0;
        Options.Clear();
    }

    // 대기 선택권마다 새 번호 발급 · 이전 응답 무효화
    private void Advance()
    {
        Ticket = pending > 0 ? ++serial : 0;
        Options = pending > 0 ? draw() : new List<AugmentSO>();
        Changed?.Invoke();
    }
}
