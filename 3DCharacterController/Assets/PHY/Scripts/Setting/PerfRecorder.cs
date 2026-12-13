using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 상태(Idle, Move, Jump ...)별로 프레임당 GC 할당과 CPU/GPU 시간을 기록해 CSV로 저장하는 측정 도구
/// 기록 시작/종료는 토글 키(기본 F9)로 한다. 종료하면 PerfLogs 폴더에 파일 3개가 생긴다
///   *_summary.csv : 상태별 요약 (GC 평균/최대, 프레임 시간 평균/p99/최대 등)
///   *_events.csv  : GC가 발생한 프레임 목록 (어느 상태 전환에서 몇 바이트인지)
///   *_meta.txt    : 측정 환경 (Unity 버전, 빌드 종류, PC 사양 등)
/// 기록 중에는 문자열 생성과 로그 출력을 하지 않아 측정값에 이 스크립트의 할당이 섞이지 않게 했다
/// </summary>
[DefaultExecutionOrder(-1000)]
public class PerfRecorder : MonoBehaviour
{
    [Header("참조 (비워 두면 같은 오브젝트에서 자동으로 찾음)")]
    [SerializeField] private PlayerStateMachine playerStateMachine;

    [Header("조작")]
    [Tooltip("기록 시작/종료를 전환하는 키")]
    [SerializeField] private Key toggleKey = Key.F9;

    [Header("기록 설정")]
    [Tooltip("파일 이름에 붙는 시나리오 이름. 예: before, after_fix1")]
    [SerializeField] private string scenarioName = "baseline";

    [Tooltip("기록을 시작한 뒤 앞쪽 몇 프레임은 버린다 (키를 누른 직후의 흔들림 제외)")]
    [SerializeField] private int warmupFrames = 30;

    [Tooltip("이 프레임 수에 도달하면 자동으로 종료하고 저장한다 (메모리 보호용)")]
    [SerializeField] private int maxFrames = 30000;

    [Tooltip("GPU 프레임 시간(FrameTimingManager)을 읽는다. 에디터에서는 값이 엉뚱하게 나올 수 있고, 이 호출이 할당을 만드는지 확인되지 않아 기본은 끈다. 빌드에서 GPU 시간이 필요할 때만 켠다")]
    [SerializeField] private bool readGpuTiming = false;

    [Header("측정 환경")]
    [Tooltip("Unity URP의 Rendering Debugger(DebugUpdater)를 끈다. 개발 빌드와 에디터에서만 생성되는 이 오브젝트가 매 프레임 입력을 확인하며 할당을 만들 수 있어, 게임 코드의 할당만 보고 싶을 때 켠다. 켜고 끈 상태는 meta 파일에 기록된다")]
    [SerializeField] private bool disableRenderingDebugger = true;

    private const string TransitionBucket = "(전환 프레임)";
    private const string AllBucket = "ALL";
    private const int ListCapacity = 30000;
    private const int EventCapacity = 8192;

    private sealed class StateStats
    {
        public string name;
        public int frames;
        public int gcFrames;
        public long gcSum;
        public long gcMax;
        public double mainSum;
        public float mainMax;
        public double updSum;
        public float updMax;
        public double lateSum;
        public float lateMax;
        public double gpuSum;
        public float gpuMax;
        public int gpuSamples;
        public readonly List<float> mainMs = new List<float>(ListCapacity);

        public StateStats(string n) { name = n; }
    }

    private struct GcEvent
    {
        public int frame;
        public float time;
        public string from;
        public string to;
        public long bytes;
        public float mainMs;
    }

    private readonly Dictionary<string, StateStats> stats = new Dictionary<string, StateStats>(32);
    private readonly List<StateStats> statsOrder = new List<StateStats>(32);
    private readonly List<GcEvent> events = new List<GcEvent>(EventCapacity);
    private readonly Dictionary<Type, string> nameCache = new Dictionary<Type, string>(16);
    private readonly FrameTiming[] timings = new FrameTiming[1];

    private StateStats total;
    private StateStats transitionStats;

    private ProfilerRecorder gcRec;
    private ProfilerRecorder mainRec;
    private ProfilerRecorder updRec;
    private ProfilerRecorder lateRec;

    private bool recording;
    private bool frameValid;
    private string startState = "None";
    private string endState = "None";
    private int capturedFrame;
    private float capturedTime;
    private int skipped;
    private int recordedFrames;
    private int droppedEvents;
    private float firstFrameTime = -1f;
    private float lastFrameTime;
    private string recordStartStamp;

    private void Awake()
    {
#if DEVELOPMENT_BUILD || UNITY_EDITOR
        // DebugUpdater는 씬 로드 직후(AfterSceneLoad)에 enableRuntimeUI가 true일 때만 만들어진다.
        // Awake는 그보다 먼저 실행되므로 여기서 미리 꺼 둔다. (이 설정이 실제로 생성을 막는지는 측정으로 확인한다)
        if (disableRenderingDebugger)
        {
            UnityEngine.Rendering.DebugManager.instance.enableRuntimeUI = false;
        }
#endif

        if (playerStateMachine == null)
        {
            playerStateMachine = GetComponent<PlayerStateMachine>();
        }

        if (playerStateMachine == null)
        {
            playerStateMachine = FindFirstObjectByType<PlayerStateMachine>();
        }
    }

    private void OnDisable()
    {
        if (recording)
        {
            StopAndSave();
        }
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;

        if (kb != null && kb[toggleKey].wasPressedThisFrame)
        {
            if (recording) StopAndSave();
            else StartRecording();

            return;
        }

        if (!recording) return;

        CommitPreviousFrame();
        startState = CurrentStateName();

        if (recordedFrames >= maxFrames)
        {
            StopAndSave();
        }
    }

    private void LateUpdate()
    {
        if (!recording) return;

        endState = CurrentStateName();
        capturedFrame = Time.frameCount;
        capturedTime = Time.time;
        frameValid = true;
    }

    // ---------- 시작 / 종료 ----------

    private void StartRecording()
    {
        stats.Clear();
        statsOrder.Clear();
        events.Clear();

        total = GetStats(AllBucket);
        transitionStats = GetStats(TransitionBucket);

        // 기록 중 새 객체가 생기지 않도록 알려진 상태 이름을 미리 만들어 둔다
        GetStats(NameOf(typeof(PlayerIdleState)));
        GetStats(NameOf(typeof(PlayerMoveState)));
        GetStats(NameOf(typeof(PlayerJumpState)));
        GetStats(NameOf(typeof(PlayerFallState)));
        GetStats(NameOf(typeof(PlayerLandState)));
        GetStats(NameOf(typeof(PlayerRollingState)));
        GetStats(NameOf(typeof(PlayerSlideState)));
        GetStats(NameOf(typeof(PlayerWallRunState)));
        GetStats(NameOf(typeof(PlayerVaultState)));
        GetStats(NameOf(typeof(PlayerMantleState)));

        gcRec = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        mainRec = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread");
        updRec = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "Update.ScriptRunBehaviourUpdate");
        lateRec = ProfilerRecorder.StartNew(ProfilerCategory.Scripts, "PreLateUpdate.ScriptRunBehaviourLateUpdate");

        skipped = 0;
        recordedFrames = 0;
        droppedEvents = 0;
        frameValid = false;
        startState = CurrentStateName();
        endState = startState;
        firstFrameTime = -1f;
        recordStartStamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        recording = true;

        Debug.Log("[PerfRecorder] 기록 시작 (다시 " + toggleKey + "를 누르면 종료하고 저장)");
    }

    private void StopAndSave()
    {
        recording = false;

        bool gcValid = gcRec.Valid;
        bool mainValid = mainRec.Valid;
        bool updValid = updRec.Valid;
        bool lateValid = lateRec.Valid;

        gcRec.Dispose();
        mainRec.Dispose();
        updRec.Dispose();
        lateRec.Dispose();

        string dir = GetOutputDirectory();
        Directory.CreateDirectory(dir);

        string safeName = MakeSafeName(scenarioName);
        string prefix = Path.Combine(dir, safeName + "_" + recordStartStamp);

        File.WriteAllText(prefix + "_summary.csv", BuildSummary(safeName), new UTF8Encoding(true));
        File.WriteAllText(prefix + "_events.csv", BuildEvents(), new UTF8Encoding(true));
        File.WriteAllText(prefix + "_meta.txt", BuildMeta(safeName, gcValid, mainValid, updValid, lateValid), new UTF8Encoding(true));

        Debug.Log("[PerfRecorder] 저장 완료: " + dir + " (프레임 " + recordedFrames + "개)");

        if (!gcValid)
        {
            Debug.LogWarning("[PerfRecorder] GC Allocated In Frame 카운터를 읽지 못했습니다. Development Build인지 확인하세요.");
        }
    }

    // ---------- 프레임 기록 ----------

    private void CommitPreviousFrame()
    {
        if (!frameValid) return;

        frameValid = false;

        if (skipped < warmupFrames)
        {
            skipped++;
            return;
        }

        // 이 시점에 읽는 카운터 값은 방금 끝난 프레임의 값이다
        long gcBytes = gcRec.Valid ? gcRec.LastValue : 0L;
        float mainMs = mainRec.Valid ? (float)(mainRec.LastValue / 1000000.0) : 0f;
        float updMs = updRec.Valid ? (float)(updRec.LastValue / 1000000.0) : 0f;
        float lateMs = lateRec.Valid ? (float)(lateRec.LastValue / 1000000.0) : 0f;
        float gpuMs = ReadGpuMs();

        bool transition = !ReferenceEquals(startState, endState);

        StateStats bucket = transition ? transitionStats : GetStats(endState);

        Accumulate(bucket, gcBytes, mainMs, updMs, lateMs, gpuMs);
        Accumulate(total, gcBytes, mainMs, updMs, lateMs, gpuMs);

        if (gcBytes > 0)
        {
            if (events.Count < EventCapacity)
            {
                GcEvent e;
                e.frame = capturedFrame;
                e.time = capturedTime;
                e.from = startState;
                e.to = endState;
                e.bytes = gcBytes;
                e.mainMs = mainMs;
                events.Add(e);
            }
            else
            {
                droppedEvents++;
            }
        }

        if (firstFrameTime < 0f) firstFrameTime = capturedTime;
        lastFrameTime = capturedTime;

        recordedFrames++;
    }

    private static void Accumulate(StateStats s, long gcBytes, float mainMs, float updMs, float lateMs, float gpuMs)
    {
        s.frames++;

        if (gcBytes > 0)
        {
            s.gcFrames++;
            s.gcSum += gcBytes;
            if (gcBytes > s.gcMax) s.gcMax = gcBytes;
        }

        s.mainSum += mainMs;
        if (mainMs > s.mainMax) s.mainMax = mainMs;
        if (s.mainMs.Count < ListCapacity) s.mainMs.Add(mainMs);

        s.updSum += updMs;
        if (updMs > s.updMax) s.updMax = updMs;

        s.lateSum += lateMs;
        if (lateMs > s.lateMax) s.lateMax = lateMs;

        if (gpuMs > 0f)
        {
            s.gpuSamples++;
            s.gpuSum += gpuMs;
            if (gpuMs > s.gpuMax) s.gpuMax = gpuMs;
        }
    }

    private float ReadGpuMs()
    {
        if (!readGpuTiming) return 0f;

        FrameTimingManager.CaptureFrameTimings();
        uint n = FrameTimingManager.GetLatestTimings(1, timings);

        return n > 0 ? (float)timings[0].gpuFrameTime : 0f;
    }

    // ---------- 이름 ----------

    private StateStats GetStats(string stateName)
    {
        if (!stats.TryGetValue(stateName, out StateStats s))
        {
            s = new StateStats(stateName);
            stats.Add(stateName, s);
            statsOrder.Add(s);
        }

        return s;
    }

    private string CurrentStateName()
    {
        PlayerBaseState state = playerStateMachine != null ? playerStateMachine.CurrentState : null;

        if (state == null) return "None";

        return NameOf(state.GetType());
    }

    // Type.Name은 호출할 때마다 문자열을 만들 수 있어서 한 번만 만들어 보관한다
    private string NameOf(Type t)
    {
        if (!nameCache.TryGetValue(t, out string n))
        {
            n = t.Name;

            if (n.StartsWith("Player")) n = n.Substring(6);
            if (n.EndsWith("State")) n = n.Substring(0, n.Length - 5);

            nameCache.Add(t, n);
        }

        return n;
    }

    // ---------- 파일 ----------

    private static string GetOutputDirectory()
    {
#if UNITY_EDITOR
        // 에디터에서는 프로젝트 폴더(Assets와 같은 위치) 아래에 만든다
        return Path.Combine(Directory.GetParent(Application.dataPath).FullName, "PerfLogs");
#else
        return Path.Combine(Application.persistentDataPath, "PerfLogs");
#endif
    }

    private static string MakeSafeName(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "run";

        StringBuilder sb = new StringBuilder(raw.Length);

        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
        }

        return sb.ToString();
    }

    private static string F(double v, string fmt)
    {
        return v.ToString(fmt, CultureInfo.InvariantCulture);
    }

    private string BuildSummary(string safeName)
    {
        StringBuilder sb = new StringBuilder(4096);

        sb.Append("Scenario,State,Frames,GCBytesTotal,GCBytesPerFrameAvg,GCBytesMax,FramesWithGC,FramesWithGCPercent,");
        sb.Append("MainThreadMsAvg,MainThreadMsP99,MainThreadMsMax,ScriptUpdateMsAvg,ScriptUpdateMsMax,");
        sb.Append("ScriptLateUpdateMsAvg,ScriptLateUpdateMsMax,GpuMsAvg,GpuMsMax\r\n");

        for (int i = 0; i < statsOrder.Count; i++)
        {
            StateStats s = statsOrder[i];
            if (s.frames == 0) continue;

            s.mainMs.Sort();
            double n = s.frames;

            sb.Append(safeName).Append(',');
            sb.Append(s.name).Append(',');
            sb.Append(s.frames).Append(',');
            sb.Append(s.gcSum).Append(',');
            sb.Append(F(s.gcSum / n, "F2")).Append(',');
            sb.Append(s.gcMax).Append(',');
            sb.Append(s.gcFrames).Append(',');
            sb.Append(F(100.0 * s.gcFrames / n, "F1")).Append(',');
            sb.Append(F(s.mainSum / n, "F3")).Append(',');
            sb.Append(F(Percentile(s.mainMs, 0.99f), "F3")).Append(',');
            sb.Append(F(s.mainMax, "F3")).Append(',');
            sb.Append(F(s.updSum / n, "F3")).Append(',');
            sb.Append(F(s.updMax, "F3")).Append(',');
            sb.Append(F(s.lateSum / n, "F3")).Append(',');
            sb.Append(F(s.lateMax, "F3")).Append(',');
            sb.Append(F(s.gpuSamples > 0 ? s.gpuSum / s.gpuSamples : 0.0, "F3")).Append(',');
            sb.Append(F(s.gpuMax, "F3")).Append("\r\n");
        }

        return sb.ToString();
    }

    private static float Percentile(List<float> sorted, float p)
    {
        if (sorted.Count == 0) return 0f;

        int idx = Mathf.Clamp(Mathf.CeilToInt(p * sorted.Count) - 1, 0, sorted.Count - 1);

        return sorted[idx];
    }

    private string BuildEvents()
    {
        StringBuilder sb = new StringBuilder(4096);

        sb.Append("Frame,TimeSec,FromState,ToState,GCBytes,MainThreadMs\r\n");

        for (int i = 0; i < events.Count; i++)
        {
            GcEvent e = events[i];

            sb.Append(e.frame).Append(',');
            sb.Append(F(e.time, "F2")).Append(',');
            sb.Append(e.from).Append(',');
            sb.Append(e.to).Append(',');
            sb.Append(e.bytes).Append(',');
            sb.Append(F(e.mainMs, "F3")).Append("\r\n");
        }

        if (droppedEvents > 0)
        {
            sb.Append("# 이벤트 목록이 가득 차 ").Append(droppedEvents).Append("건을 기록하지 못함\r\n");
        }

        return sb.ToString();
    }

    private string BuildMeta(string safeName, bool gcValid, bool mainValid, bool updValid, bool lateValid)
    {
        StringBuilder sb = new StringBuilder(2048);

        sb.Append("시나리오: ").Append(safeName).Append("\r\n");
        sb.Append("기록 시각: ").Append(recordStartStamp).Append("\r\n");
        sb.Append("기록 프레임 수: ").Append(recordedFrames).Append(" (앞 ").Append(warmupFrames).Append("프레임 제외)\r\n");
        sb.Append("기록 시간(초): ").Append(F(firstFrameTime < 0f ? 0.0 : lastFrameTime - firstFrameTime, "F1")).Append("\r\n");
        sb.Append("씬: ").Append(gameObject.scene.name).Append("\r\n\r\n");

        sb.Append("Unity: ").Append(Application.unityVersion).Append("\r\n");
        sb.Append("에디터 실행: ").Append(Application.isEditor).Append("\r\n");
        sb.Append("Development Build: ").Append(Debug.isDebugBuild).Append("\r\n");
#if ENABLE_IL2CPP
        sb.Append("스크립팅 백엔드: IL2CPP\r\n");
#else
        sb.Append("스크립팅 백엔드: Mono\r\n");
#endif
        sb.Append("GC 모드: ").Append(UnityEngine.Scripting.GarbageCollector.GCMode).Append("\r\n");
        sb.Append("해상도: ").Append(Screen.width).Append("x").Append(Screen.height).Append("\r\n");
        sb.Append("VSync: ").Append(QualitySettings.vSyncCount).Append("\r\n");
        sb.Append("Target Frame Rate: ").Append(Application.targetFrameRate).Append("\r\n");
        sb.Append("Fixed Timestep: ").Append(F(Time.fixedDeltaTime, "F4")).Append("\r\n\r\n");

        sb.Append("CPU: ").Append(SystemInfo.processorType).Append("\r\n");
        sb.Append("GPU: ").Append(SystemInfo.graphicsDeviceName).Append("\r\n");
        sb.Append("RAM(MB): ").Append(SystemInfo.systemMemorySize).Append("\r\n");
        sb.Append("OS: ").Append(SystemInfo.operatingSystem).Append("\r\n\r\n");

        sb.Append("카운터 읽기 성공 여부 (False면 해당 열은 0)\r\n");
        sb.Append("  GC Allocated In Frame: ").Append(gcValid).Append("\r\n");
        sb.Append("  Main Thread: ").Append(mainValid).Append("\r\n");
        sb.Append("  Script Update: ").Append(updValid).Append("\r\n");
        sb.Append("  Script LateUpdate: ").Append(lateValid).Append("\r\n\r\n");

        sb.Append("참고\r\n");
        sb.Append("  - GC 값은 방금 끝난 프레임의 값이고 그 프레임이 끝난 시점의 상태에 붙인다. 상태가 바뀐 프레임은 (전환 프레임)에 모은다.\r\n");
        sb.Append("  - GPU 시간은 Read Gpu Timing을 켰을 때만 기록한다 (꺼져 있으면 0). 프레임 몇 개 늦게 들어오고 에디터에서는 신뢰하기 어렵다.\r\n");
        sb.Append("Read Gpu Timing: ").Append(readGpuTiming).Append("\r\n");
        sb.Append("Rendering Debugger 끔 (Awake에서 enableRuntimeUI=false): ").Append(disableRenderingDebugger).Append("\r\n");
        sb.Append("  - Main Thread 시간은 VSync 대기를 포함할 수 있다. 코드 비용은 ScriptUpdate 열이 더 정확하다.\r\n");

        return sb.ToString();
    }
}