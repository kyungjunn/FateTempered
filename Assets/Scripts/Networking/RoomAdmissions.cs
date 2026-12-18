using System;
using System.Collections.Generic;

// 입장 슬롯 예약 · 연결 및 동기화 확인 · 만료 회수
internal sealed class RoomAdmissions
{
    private readonly Dictionary<ulong, PendingAdmission> entries = new();
    public int Count => entries.Count;
    public bool Remove(ulong id) => entries.Remove(id);
    public void Clear() => entries.Clear();

    // 접속 대기 인원 포함 정원 검사
    public bool Reserve(ulong id, string name, int members, double deadline, out string reason)
    {
        reason = null;
        if (entries.TryGetValue(id, out var existing))
        {
            if (existing.DisplayName != name) reason = "A different admission is already pending for this client.";
        }
        else if (members + Count >= 2) reason = "The room is full.";
        else entries.Add(id, new PendingAdmission(name, deadline));
        return reason == null;
    }

    public bool MarkConnected(ulong id)
    {
        if (!entries.TryGetValue(id, out var entry)) return false;
        entry.Connected = true;
        return true;
    }

    public bool MarkSynchronized(ulong id)
    {
        if (!entries.TryGetValue(id, out var entry)) return false;
        entry.Synchronized = true;
        return true;
    }

    // 접속·동기화 모두 완료된 참가자만 승인
    public bool TryGetReadyName(ulong id, out string name)
    {
        name = null;
        if (!entries.TryGetValue(id, out var entry) || !entry.Synchronized || !entry.Connected) return false;
        name = entry.DisplayName;
        return true;
    }

    public List<ulong> Expired(double now)
    {
        List<ulong> expired = null;
        foreach (var entry in entries)
            if (now >= entry.Value.Deadline)
                (expired ??= new List<ulong>()).Add(entry.Key);
        return expired;
    }

    private sealed class PendingAdmission
    {
        public readonly string DisplayName;
        public readonly double Deadline;
        public bool Connected;
        public bool Synchronized;

        // 표시 이름·로컬 제한 시간 고정 및 완료 조건 초기화.
        public PendingAdmission(string displayName, double deadline)
        {
            DisplayName = displayName;
            Deadline = deadline;
            Connected = false;
            Synchronized = false;
        }
    }
}
