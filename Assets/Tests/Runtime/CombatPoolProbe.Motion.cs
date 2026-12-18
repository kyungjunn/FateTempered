#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.AI;

// 거리별 수신량 · 보간 포함 위치 오차 · 재대여 전 임계값 복구
public sealed partial class CombatPoolProbe
{
    IEnumerator MotionComparison()
    {
        // 접근·이탈 경계 · 근거리 우선 · 구간 왕복 방지
        if (EnemyNetworkRole.MotionInterval(1, 225) != 1 || EnemyNetworkRole.MotionInterval(2, 225) != 2 ||
            EnemyNetworkRole.MotionInterval(3, 900) != 3 || EnemyNetworkRole.MotionInterval(2, 900) != 2 ||
            EnemyNetworkRole.MotionInterval(3, 196) != 1 || EnemyNetworkRole.MotionInterval(1, 1089) != 3)
            throw new Exception("motion boundary failed");

        var marker = new GameObject("Distance reference").AddComponent<PlayerHealth>();
        var second = new GameObject("Close teammate").AddComponent<PlayerHealth>();
        second.transform.position = Point(1);
        second.gameObject.SetActive(false);
        Write("motion,phase,seconds,rxBytes,dataEvents,meanMeters,p95Meters,maxMeters,settledMeters,settledDegrees");
        for (int round = 0; round < 2; round++)
        {
            // 동일 경로 · 기준은 생존자 없음 · 두 번째 회차는 역순
            for (int n = 0; n < 4; n++)
            {
                int band = round == 0 ? n : 3 - n;
                marker.gameObject.SetActive(band != 0);
                marker.transform.position = new Vector3(56, 4, band == 1 ? 68 : band == 2 ? 47 : 25);
                string label = new[] { "base", "near", "mid", "far" }[band] + round;
                yield return MeasureMotion(label, band, second.gameObject);
            }
        }
        marker.gameObject.SetActive(true);
        marker.transform.position = Point(0) - Vector3.forward * 42;
        yield return VerifyMotionPriority();
        Destroy(marker.gameObject);
        Destroy(second.gameObject);
        yield return null;
        Write("PASS motion boundaries, closest player, settle, pool reset");
    }

    // 원거리에서 작은 이동 후 정지 · 공격·사망 시 거리 제한 해제
    IEnumerator VerifyMotionPriority()
    {
        var actor = Spawn(enemy, Point(0));
        var agent = actor.GetComponent<NavMeshAgent>();
        var motion = actor.GetComponent<NetworkTransform>();
        var defaults = enemy.GetComponent<NetworkTransform>();
        yield return new WaitForSecondsRealtime(.45f);
        var copy = client.SpawnManager.SpawnedObjects[batch[0].NetworkObjectId];
        if (!agent.Warp(Point(0) + Vector3.forward * .08f)) throw new Exception("short step failed");
        yield return new WaitForSecondsRealtime(.65f);
        if (Vector3.Distance(actor.transform.position, copy.transform.position) > .025f)
            throw new Exception("small final step missing");

        // 표적은 플레이어 목록에 등록하지 않아 거리 설정을 원거리로 유지
        var target = new GameObject("Attack fixture");
        target.transform.position = actor.transform.position + Vector3.forward * .25f;
        if (!actor.GetComponent<EnemyAttack>().TryAttack(target.transform))
            throw new Exception("attack did not start");
        for (int phase = 0; phase < 2; phase++)
        {
            if (phase == 1) actor.GetComponent<EnemyHealth>().TakeDamage(10000);
            yield return new WaitForSecondsRealtime(.1f);
            float until = Time.realtimeSinceStartup + .18f;
            while (Time.realtimeSinceStartup < until)
            {
                if (motion.PositionThreshold != defaults.PositionThreshold ||
                    motion.RotAngleThreshold != defaults.RotAngleThreshold)
                    throw new Exception("combat motion throttled");
                yield return null;
            }
        }
        Destroy(target);
        batch.Clear();
        yield return new WaitForSecondsRealtime(2.1f);
        if (actor.activeSelf || client.SpawnManager.SpawnedObjects.Count != 0)
            throw new Exception("priority fixture did not return");
        Write("PASS short final step, attack, death, automatic return");
    }

    IEnumerator MeasureMotion(string label, int band, GameObject teammate)
    {
        const int count = 8, steps = 60;
        var agents = new NavMeshAgent[count];
        var replicas = new Transform[count];
        var samples = new List<float>(count * steps);
        var defaults = enemy.GetComponent<NetworkTransform>();
        for (int i = 0; i < count; i++)
        {
            agents[i] = Spawn(enemy, Point(i)).GetComponent<NavMeshAgent>();
            agents[i].updateRotation = false;
        }
        yield return new WaitForSecondsRealtime(.55f);
        for (int i = 0; i < count; i++)
            replicas[i] = client.SpawnManager.SpawnedObjects[batch[i].NetworkObjectId].transform;

        // 60회 직선 이동 · 매 단계 0.1m 전진과 1도 회전
        ResetTraffic();
        float startTime = Time.realtimeSinceStartup;
        float sum = 0;
        int tick = host.ServerTime.Tick;
        bool relaxed = false;
        var motion = batch[0].GetComponent<NetworkTransform>();
        for (int step = 1; step <= steps; step++)
        {
            for (int i = 0; i < count; i++)
            {
                if (!agents[i].Warp(Point(i) + Vector3.forward * (.1f * step)))
                    throw new Exception("motion warp failed");
                agents[i].transform.rotation = Quaternion.Euler(0, step, 0);
            }
            do { yield return null; } while (tick == host.ServerTime.Tick);
            tick = host.ServerTime.Tick;
            relaxed |= motion.PositionThreshold > defaults.PositionThreshold;
            for (int i = 0; i < count; i++)
            {
                float delta = Vector3.Distance(agents[i].transform.position, replicas[i].position);
                samples.Add(delta);
                sum += delta;
            }
        }
        // 전송 대기 포함 · 정지 후 남은 위치와 각도 확인
        yield return new WaitForSecondsRealtime(.6f);
        float elapsed = Time.realtimeSinceStartup - startTime;
        float rest = 0, angle = 0;
        for (int i = 0; i < count; i++)
        {
            var pose = agents[i].transform;
            rest = Mathf.Max(rest, Vector3.Distance(pose.position, replicas[i].position));
            angle = Mathf.Max(angle, Quaternion.Angle(pose.rotation, replicas[i].rotation));
        }
        samples.Sort();
        float p95 = samples[Mathf.CeilToInt(samples.Count * .95f) - 1];
        Write(FormattableString.Invariant($"motion,{label},{elapsed:F3},{outgoing.Bytes},{outgoing.Messages},{sum/samples.Count:F4},{p95:F4},{samples[samples.Count-1]:F4},{rest:F4},{angle:F3}"));
        if (relaxed != (band >= 2) || rest > .05f || angle > .5f || p95 > .85f)
            throw new Exception("motion drift or interval mismatch " + label);

        // 두 번째 플레이어 근접 · 원거리 제한 즉시 해제
        if (band == 3)
        {
            teammate.SetActive(true);
            yield return new WaitForSecondsRealtime(.15f);
            for (int i = 0; i < 10; i++)
            {
                yield return null;
                if (motion.PositionThreshold != defaults.PositionThreshold ||
                    motion.RotAngleThreshold != defaults.RotAngleThreshold)
                    throw new Exception("closest player ignored");
            }
            teammate.SetActive(false);
        }
        foreach (var agent in agents) agent.updateRotation = enemy.GetComponent<NavMeshAgent>().updateRotation;
        foreach (var net in batch)
        {
            net.Despawn(true);
            var sync = net.GetComponent<NetworkTransform>();
            if (sync.PositionThreshold != defaults.PositionThreshold || sync.RotAngleThreshold != defaults.RotAngleThreshold)
                throw new Exception("pooled thresholds leaked");
        }
        batch.Clear();
        yield return new WaitForSecondsRealtime(.35f);
        if (client.SpawnManager.SpawnedObjects.Count != 0) throw new Exception("motion replica leak");
    }
}
#endif
