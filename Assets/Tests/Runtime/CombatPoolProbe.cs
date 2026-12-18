#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Stopwatch = System.Diagnostics.Stopwatch;

// Map 단독 편집기 검사. 두 NGO 피어가 한 프로세스의 루프백으로 통신한다.
public sealed partial class CombatPoolProbe : MonoBehaviour
{
    const string Key = "Fate.CombatProbe";
    [MenuItem("Tools/FateTempered/Combat/Measure pooling and NGO traffic")]
    static void Run()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
            scene.path != "Assets/Scenes/Map.unity" || scene.isDirty || SceneManager.sceneCount != 1 ||
            UnityEditor.SceneManagement.EditorSceneManager.playModeStartScene != null)
        {
            Debug.LogWarning("저장된 Map 씬만 열고 시작 씬 지정을 해제한 뒤 실행하세요.");
            return;
        }
        string path = Path.GetFullPath("Library/CombatQA/" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
        Debug.Log("Combat QA " + path);
        SessionState.SetString(Key, path);
        EditorApplication.EnterPlaymode();
    }

    string folder;
    NetworkManager host, client;
    GameObject enemy, wave, hit, sword, kunai;
    float start;
    readonly Traffic incoming = new(), outgoing = new();
    readonly List<NetworkObject> batch = new();
    sealed class Traffic
    {
        public long Bytes;
        public int Messages;
        public void Read(NetworkEvent evt, ulong id, ArraySegment<byte> data, float time)
        {
            if (evt != NetworkEvent.Data) return;
            Bytes += data.Count;
            Messages++;
        }
        public void Clear() { Bytes = 0; Messages = 0; }
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Begin()
    {
        var dir = SessionState.GetString(Key, "");
        SessionState.EraseString(Key);
        if (dir.Length == 0 || SceneManager.GetActiveScene().path != "Assets/Scenes/Map.unity") return;
        var probe = new GameObject("CombatPoolProbe").AddComponent<CombatPoolProbe>();
        probe.folder = dir;
        probe.start = Time.realtimeSinceStartup;
        Directory.CreateDirectory(dir);
    }
    void Update()
    {
        if (Time.realtimeSinceStartup-start < 125) return;
        Write("FAIL timeout");
        EditorApplication.isPlaying = false;
    }
    void Write(string msg) => File.AppendAllText(folder+"/run.txt", msg+"\n");
    static GameObject Load(string path) => AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/"+path+".prefab");
    static Vector3 Point(int n) => new Vector3(51+2*(n%6),4.1f,67+2*(n/6));

    // 호스트와 게스트 분리 · 루프백 수신 이벤트 계측
    NetworkManager Peer(bool server)
    {
        var go = new GameObject(server ? "QA Host" : "QA Guest");
        go.SetActive(false);
        var transport = go.AddComponent<UnityTransport>();
        var manager = go.AddComponent<NetworkManager>();
        manager.NetworkConfig = new NetworkConfig { NetworkTransport=transport, EnableSceneManagement=false,
            TickRate=30, ConnectionApproval=false, PlayerPrefab=null };
        manager.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(
            AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/Prefabs/Manager/NetworkTestPrefabs.asset"));
        go.SetActive(true);
        transport.SetConnectionData("127.0.0.1",18873,"127.0.0.1");
        transport.OnTransportEvent += (server ? incoming : outgoing).Read;
        if (!(server ? manager.StartHost() : manager.StartClient())) throw new Exception("start failed");
        PlayerProjectilePool.Register(manager);
        CombatSpawnPool.Register(manager);
        return manager;
    }

    // 첫 배치 포함 생성 수 추적 · 대여와 반환 시간 분리
    IEnumerator Local(GameObject prefab, int width)
    {
        var items = new GameObject[width];
        var distinct = new HashSet<GameObject>();
        for (int round=0;round<=8;round++)
        {
            long stamp=Stopwatch.GetTimestamp();
            for(int i=0;i<width;i++) items[i]=LocalRent(prefab,i);
            double ms=(Stopwatch.GetTimestamp()-stamp)*1000d/Stopwatch.Frequency;
            foreach (var item in items) distinct.Add(item);
            if(distinct.Count!=width)throw new Exception("local reuse failed "+prefab.name);
            yield return null;
            if(prefab == enemy && items.Any(x=>x.GetComponent<EnemyHealth>().IsDead || !x.GetComponent<NavMeshAgent>().isOnNavMesh))
                throw new Exception("enemy reset failed");
            stamp=Stopwatch.GetTimestamp();
            for (int i=0; i<width; ++i)
                if (prefab==hit) bursts[i].Release();
                else CombatSpawnPool.Release(items[i]);
            double releaseMs=(Stopwatch.GetTimestamp()-stamp)*1000d/Stopwatch.Frequency;
            Write(FormattableString.Invariant($"local,{prefab.name},{round},{width},{distinct.Count},{ms:F4},NA,{releaseMs:F4},NA"));
            yield return null;
        }
    }
    readonly SkillBurstPool.Entry[] bursts = new SkillBurstPool.Entry[16];

    GameObject LocalRent(GameObject prefab, int i)
    {
        if (prefab != hit) return CombatSpawnPool.For(gameObject).Rent(prefab, Point(i), Quaternion.identity);
        bursts[i] = SkillBurstPool.For(gameObject).Play(prefab, Point(i), Quaternion.identity, 1, 10);
        return bursts[i].Object;
    }

    GameObject Spawn(GameObject prefab, Vector3 pos)
    {
        var o = prefab==kunai ? host.GetComponent<PlayerProjectilePool>().Rent(prefab.GetComponent<DamageProjectile>(),pos,Quaternion.identity).gameObject :
            prefab==sword ? Instantiate(prefab,pos,Quaternion.identity) :
            CombatSpawnPool.For(host.gameObject).Rent(prefab,pos,Quaternion.identity);
        var net = o.GetComponent<NetworkObject>();
        if (prefab==kunai) o.GetComponent<NetworkProjectile>().PrepareForSpawn(host,1,false,false,false);
        if (prefab==enemy) {
            o.GetComponent<EnemyAI>().enabled=false;
            o.GetComponent<EnemyHealth>().ApplyHealthMultiplier(1.4f);
        }
        net.Spawn(true);
        batch.Add(net);
        return o;
    }
    void ResetTraffic() { outgoing.Clear(); incoming.Clear(); }
    void Report(string phase,double elapsed)
    {
        Write(FormattableString.Invariant($"net,{phase},{elapsed:F3},{outgoing.Bytes},{outgoing.Messages},{incoming.Bytes},{incoming.Messages},{client.SpawnManager.SpawnedObjects.Count}"));
        ResetTraffic();
    }
    IEnumerator NetworkBatch(GameObject prefab,int count)
    {
        var originals=new HashSet<GameObject>();
        var copies=new HashSet<GameObject>();
        for(int round=0;round<2;round++)
        {
            ResetTraffic();
            float t=Time.realtimeSinceStartup;
            for(int i=0;i<count;i++) Spawn(prefab,Point(i));
            yield return new WaitForSecondsRealtime(.55f);
            Report(prefab.name+"-spawn"+round,Time.realtimeSinceStartup-t);
            if(client.SpawnManager.SpawnedObjects.Count!=count)throw new Exception("replica count: "+prefab.name);
            t=Time.realtimeSinceStartup;
            foreach(var obj in batch) originals.Add(obj.gameObject);
            foreach(var obj in client.SpawnManager.SpawnedObjects.Values) copies.Add(obj.gameObject);
            Write($"unique {prefab.name} host={originals.Count} guest={copies.Count}");
            if(originals.Count!=count || copies.Count!=count) throw new Exception("not reused: "+prefab.name);
            int steps=0;
            int tick=host.ServerTime.Tick;
            while(steps<60)
            {
                yield return null;
                if(host.ServerTime.Tick==tick) continue;
                tick=host.ServerTime.Tick;
                steps++;
                for(int i=0;i<count;i++){
                    var p=Point(i)+Vector3.forward*(steps*.10f);
                    if(prefab==enemy) batch[i].GetComponent<NavMeshAgent>().Warp(p);
                    else batch[i].transform.position=p;
                    if (prefab==enemy && steps%15==0) batch[i].GetComponent<EnemyHealth>().TakeDamage(1);
                }
            }
            yield return new WaitForSecondsRealtime(.15f);
            Report(prefab.name+"-move"+round,Time.realtimeSinceStartup-t);
            var replica=client.SpawnManager.SpawnedObjects[batch[0].NetworkObjectId];
            Write($"check {prefab.name} positionDelta={Vector3.Distance(replica.transform.position,batch[0].transform.position):F3}");
            foreach(var net in batch)
            {
                var other=client.SpawnManager.SpawnedObjects[net.NetworkObjectId];
                if (Vector3.Distance(net.transform.position,other.transform.position)>.75f)
                    throw new Exception("motion mismatch "+prefab.name);
            }
            if(prefab==enemy) {
                var serverHp=batch[0].GetComponent<EnemyHealth>();
                var clientHp=replica.GetComponent<EnemyHealth>();
                Write($"hp host={serverHp.CurrentHealth}/{serverHp.MaxHealth} guest={clientHp.CurrentHealth}/{clientHp.MaxHealth}");
                if(clientHp.CurrentHealth!=serverHp.CurrentHealth || clientHp.MaxHealth!=serverHp.MaxHealth)throw new Exception("hp mismatch");
            }
            t=Time.realtimeSinceStartup;
            foreach(var item in batch) item.Despawn(true);
            batch.Clear();
            yield return new WaitForSecondsRealtime(.4f);
            Report(prefab.name+"-return"+round,Time.realtimeSinceStartup-t);
            if(client.SpawnManager.SpawnedObjects.Count!=0)throw new Exception("orphan replica");
        }
    }
    IEnumerator Effects()
    {
        var owner=Spawn(sword,Point(0));
        yield return new WaitForSecondsRealtime(.7f);
        var remote=client.SpawnManager.SpawnedObjects[batch[0].NetworkObjectId].GetComponent<NetworkSkillPresentation>();
        ResetTraffic();
        float t=Time.realtimeSinceStartup;
        yield return new WaitForSecondsRealtime(1);
        Report("owner-idle",Time.realtimeSinceStartup-t);
        var legacy = new GameObject[8];
        for (int round=0; round<4; round++)
        {
            // 같은 연결과 플레이어에서 기존 스냅샷과 시작·종료 전송을 번갈아 비교한다.
            bool pooled = (round%2)==1;
            string label = (pooled ? "burst" : "snapshot") + round/2;
            t=Time.realtimeSinceStartup;
            for(int i=0;i<8;i++)
            {
                if (pooled)
                    bursts[i]=SkillBurstPool.For(owner).Play(hit,Point(i),Quaternion.identity,1,10);
                else
                {
                    legacy[i]=Instantiate(hit,Point(i),Quaternion.identity);
                    foreach(var system in legacy[i].GetComponentsInChildren<ParticleSystem>(true))
                    {
                        var main=system.main;
                        main.loop=false;
                        system.Clear(false);
                        system.Play(false);
                    }
                    NetworkSkillPresentation.Track(owner,legacy[i],hit,false);
                }
            }
            yield return new WaitForSecondsRealtime(1);
            Report(label+"-play",Time.realtimeSinceStartup-t);
            Write("remote effects "+remote.ActiveReplicaCount);
            if(remote.ActiveReplicaCount!=8)throw new Exception("missing impact");
            t=Time.realtimeSinceStartup;
            for(int i=0;i<8;i++)
            {
                if (pooled) bursts[i].Release();
                else Destroy(legacy[i]);
            }
            yield return new WaitForSecondsRealtime(.3f);
            Report(label+"-stop",Time.realtimeSinceStartup-t);
            Write("remote effects after return "+remote.ActiveReplicaCount);
            if(remote.ActiveReplicaCount!=0)throw new Exception("orphan impact");
        }

        var timed=SkillBurstPool.For(owner).Play(hit,Point(0),Quaternion.identity,.5f,.4f);
        yield return new WaitForSecondsRealtime(.2f);
        if(remote.ActiveReplicaCount!=1)throw new Exception("timed burst missing");
        yield return new WaitForSecondsRealtime(.5f);
        if(remote.ActiveReplicaCount!=0 || timed.Object.activeSelf)throw new Exception("timed release failed");
        Write("PASS timed burst");
        batch[0].Despawn(true);batch.Clear();
    }
    // 실제 사망·음파 만료 후 동일 객체 재사용 확인
    IEnumerator Recycle()
    {
        var original=Spawn(enemy,Point(0));
        var shot=Spawn(wave,Point(1)+Vector3.up*15);
        shot.GetComponent<BatSonicProjectile>().Launch(original.transform,Vector3.up,5);
        yield return new WaitForSecondsRealtime(.4f);
        var copy=client.SpawnManager.SpawnedObjects[batch[0].NetworkObjectId].gameObject;
        original.GetComponent<EnemyHealth>().TakeDamage(10000);
        yield return new WaitForSecondsRealtime(.4f);
        if (!copy.GetComponent<EnemyHealth>().IsDead) throw new Exception("death did not replicate");
        yield return new WaitForSecondsRealtime(2.1f);
        if (original.activeSelf || shot.activeSelf || copy.activeSelf || client.SpawnManager.SpawnedObjects.Count!=0)
            throw new Exception("automatic return failed");
        batch.Clear();
        var next=Spawn(enemy,Point(3));
        var nextShot=Spawn(wave,Point(4)+Vector3.up*15);
        yield return new WaitForSecondsRealtime(.5f);
        if (original!=next || nextShot!=shot || copy!=client.SpawnManager.SpawnedObjects[batch[0].NetworkObjectId].gameObject ||
            !next.GetComponent<NavMeshAgent>().isOnNavMesh || copy.GetComponent<NavMeshAgent>().enabled)
            throw new Exception("reuse or authority failed");
        foreach(var obj in new[]{next,copy})
        {
            var hp=obj.GetComponent<EnemyHealth>();
            if (hp.IsDead || hp.CurrentHealth!=28 || hp.MaxHealth!=28 || !obj.GetComponent<Collider>().enabled)
                throw new Exception("respawn state failed");
        }
        foreach(var obj in batch) obj.Despawn(true);
        batch.Clear();
        yield return new WaitForSecondsRealtime(.4f);
        Write("PASS lethal, wave expiry, respawn, HP, collider, authority");
    }

    // 일반 몬스터 5종의 부활 상태와 단발 효과 재생 검사
    IEnumerator OfflineReuse()
    {
        var pool=CombatSpawnPool.For(gameObject);
        var sources=new[]{"LevelOne/SlimeEnemy","LevelOne/BatEnemy","LevelOne/GhostEnemy","SkeletonEnemy","GiantEnemy"}
            .Select(name=>Load("Enemy/"+name)).ToArray();
        var originals=new GameObject[sources.Length];
        for(int i=0;i<sources.Length;i++)
        {
            var obj=originals[i]=pool.Rent(sources[i],Point(i),Quaternion.identity);
            var hp=obj.GetComponent<EnemyHealth>();
            hp.ApplyHealthMultiplier(1.4f);
            hp.TakeDamage(int.MaxValue);
        }
        yield return new WaitForSeconds(3);
        for(int i=0;i<sources.Length;i++)
        {
            if(originals[i].activeSelf)throw new Exception("delayed recycle failed "+sources[i].name);
            var obj=pool.Rent(sources[i],Point(i),Quaternion.identity);
            var hp=obj.GetComponent<EnemyHealth>();
            if (obj!=originals[i] || hp.IsDead || hp.CurrentHealth!=sources[i].GetComponent<EnemyHealth>().MaxHealth ||
                !obj.GetComponent<EnemyAI>().enabled || !obj.GetComponent<NavMeshAgent>().isOnNavMesh ||
                !obj.GetComponentsInChildren<Collider>().Any(c=>c.enabled))
                throw new Exception("offline respawn failed "+sources[i].name);
            CombatSpawnPool.Release(obj);
            Write("PASS offline respawn "+sources[i].name);
        }
        foreach(var name in new[]{"AoE effects/AoE slash orange","Sparks/Sparks explode white","Slash effects/Charge slash blue"})
        {
            var source=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Magic effects pack/Prefabs/"+name+".prefab");
            var first=SkillBurstPool.For(gameObject).Play(source,Point(0),Quaternion.identity,2,1);
            first.Release();
            var second=SkillBurstPool.For(gameObject).Play(source,Point(1),Quaternion.identity,.5f,1);
            if(first!=second || second.Object.transform.localScale!=source.transform.localScale*.5f ||
                !second.Particles.Any(p=>p.isPlaying)) throw new Exception("burst reuse failed "+name);
            second.Release();
            Write("PASS burst reuse "+name);
        }
    }

    IEnumerator Start()
    {
        Application.runInBackground=true;
        Write($"Unity {Application.unityVersion} platform={Application.platform} tick=30");
        Write("local,prefab,round,width,unique,rentMs,NA,releaseMs,NA");
        Write("net,phase,seconds,guestRxBytes,guestEvents,hostRxBytes,hostEvents,guestSpawned");
        enemy=Load("Enemy/LevelOne/SlimeEnemy"); wave=Load("Enemy/LevelOne/BatSonicWave");
        kunai=Load("Projectile/NinjaKunaiProjectile"); sword=Load("Player/SwordPlayer");
        hit=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Hits Effects FREE/Prefab/Basic Hit 2.prefab");

        yield return null;
        foreach(var p in new[]{enemy,wave,hit})yield return Local(p,p==enemy?8:16);
        yield return OfflineReuse();
        Write("loopback");
        host=Peer(true);
        client=Peer(false);
        while(!client.IsConnectedClient)yield return null;
        Write("connected");
        yield return new WaitForSecondsRealtime(.6f);
        ResetTraffic();
        float t=Time.realtimeSinceStartup;
        yield return new WaitForSecondsRealtime(1);
        Report("idle",Time.realtimeSinceStartup-t);
        foreach(var p in new[]{enemy,wave,kunai})yield return NetworkBatch(p,8);
        yield return MotionComparison();
        yield return Effects();
        yield return Recycle();
        client.Shutdown();
        yield return new WaitForSecondsRealtime(.4f);
        Destroy(client.gameObject);
        yield return null;
        host.Shutdown();
        yield return new WaitForSecondsRealtime(.5f);
        Destroy(host.gameObject);
        yield return null;
        Write("DONE");
        EditorApplication.isPlaying=false;
    }
}
#endif
