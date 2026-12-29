using System;
using EndlessCarDriving.Core;
using EndlessCarDriving.Traffic;
using EndlessCarDriving.Vehicle;
using UnityEngine;

namespace EndlessCarDriving.Race
{
    public enum RacePhase { Idle, Countdown, Racing, Finished }

    public enum RaceOutcome { None, Won, Lost, Crashed }

    /// <summary>
    /// Runs the race mode: puts both cars on the grid, counts down with the start lights, follows both cars over the chosen
    /// distance, and hands the result over when the first one crosses the finish line. The game manager adds it to itself.
    /// </summary>
    public sealed class RaceDirector : MonoBehaviour
    {
        public static RaceDirector Instance { get; private set; }

        public static readonly float[] DistancesKm = { 1f, 2f, 5f, 10f };
        private const string DistanceKey = "EndlessVR_RaceDistance";
        private const int RivalLane = 1; // beside the player, on the left
        private const float GetReadySeconds = 1.6f;
        private const float RollOutSeconds = 3.2f;
        // The painted lines lie where the noses of the cars are when they start and when they have covered the distance
        private const float NoseM = RivalCar.HalfLength + 0.35f;

        private static readonly Color RivalRed = new Color(0.78f, 0.03f, 0.04f);
        private static readonly Color RivalYellow = new Color(0.95f, 0.62f, 0.03f);

        private EndlessGameManager gm;
        private VRCarController car;
        private RivalCar rival;
        private RaceGate startGate, finishGate;
        private AudioSource sound;
        private AudioClip beep, go, win, lose;
        private int runNumber;
        private int distanceIndex;
        private float timer;
        private float startZ;

        public RacePhase Phase { get; private set; }
        public RaceOutcome Outcome { get; private set; }
        public float RaceTime { get; private set; }
        /// <summary>3, 2, 1 while the lights come on, 0 before that and after the start.</summary>
        public int Count { get; private set; }
        public float PlayerMetres { get; private set; }
        public float RivalMetres { get; private set; }
        public float LengthMetres { get; private set; } = 1000f;
        /// <summary>How far the player is in front; negative behind.</summary>
        public float LeadMetres => PlayerMetres - RivalMetres;
        /// <summary>Seconds between the two cars at the finish, from the distance and the speed of the one behind.</summary>
        public float FinishGapSeconds { get; private set; }
        public Color RivalColor { get; private set; } = RivalRed;

        /// <summary>The cars are on the grid, the light went green, or the first car crossed the line.</summary>
        public event Action PhaseChanged;
        public event Action DistanceChanged;

        public int DistanceIndex
        {
            get => distanceIndex;
            set
            {
                int v = Mathf.Clamp(value, 0, DistancesKm.Length - 1);
                if (v == distanceIndex) return;
                distanceIndex = v;
                PlayerPrefs.SetInt(DistanceKey, v);
                DistanceChanged?.Invoke();
            }
        }

        public float DistanceKm => DistancesKm[distanceIndex];

        public static string FormatTime(float seconds)
        {
            int hundredths = Mathf.FloorToInt(seconds * 100f);
            return $"{hundredths / 6000}:{hundredths / 100 % 60:00}.{hundredths % 100:00}";
        }

        private void Awake()
        {
            Instance = this;
            distanceIndex = Mathf.Clamp(PlayerPrefs.GetInt(DistanceKey, 1), 0, DistancesKm.Length - 1);
        }

        private void Start()
        {
            gm = EndlessGameManager.Instance;
            car = FindAnyObjectByType<VRCarController>();
            gm.OnGameStateChanged += HandleGameStateChanged;
            gm.OnGameModeChanged += HandleModeChanged;
            HandleModeChanged(gm.GameMode);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (gm == null) return;
            gm.OnGameStateChanged -= HandleGameStateChanged;
            gm.OnGameModeChanged -= HandleModeChanged;
        }

        // Loading the rival takes a moment, so it happens in the menu and not at the start
        private void HandleModeChanged(DriveGameMode mode)
        {
            if (mode == DriveGameMode.Race) Prepare();
        }

        private bool Prepare()
        {
            if (rival != null) return true;
            rival = Load<RivalCar>("Race/RivalCar");
            startGate = Load<RaceGate>("Race/StartGate");
            finishGate = Load<RaceGate>("Race/FinishGate");
            if (rival == null || startGate == null || finishGate == null || car == null)
            {
                Debug.LogError("[RaceDirector] The race assets are missing. Run Tools/Endless Car Driving/Build Race Assets.");
                rival = null;
                return false;
            }

            sound = gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false;
            sound.spatialBlend = 0f;
            sound.priority = 10;
            beep = Tone("RaceBeep", 0.22f, 0.9f, 520f);
            go = Tone("RaceGo", 0.75f, 1f, 1040f, 1046f);
            win = Melody("RaceWin", 523f, 659f, 784f, 1047f, 784f, 1047f);
            lose = Melody("RaceLose", 392f, 349f, 311f, 262f);
            return true;
        }

        private static T Load<T>(string path) where T : Component
        {
            var prefab = Resources.Load<GameObject>(path);
            if (prefab == null) return null;
            var copy = Instantiate(prefab);
            copy.name = prefab.name;
            copy.SetActive(false);
            return copy.GetComponent<T>();
        }

        private void HandleGameStateChanged(GameState state)
        {
            if (state == GameState.Playing)
            {
                if (gm.RunNumber == runNumber) return; // only resumed
                runNumber = gm.RunNumber;
                if (gm.GameMode == DriveGameMode.Race && Prepare()) SetUpGrid();
                else Clear();
            }
            else if (state == GameState.Menu)
            {
                Clear();
            }
        }

        private void SetUpGrid()
        {
            LengthMetres = DistanceKm * 1000f;
            startZ = car.StartPosition.z;
            Outcome = RaceOutcome.None;
            RaceTime = PlayerMetres = RivalMetres = FinishGapSeconds = 0f;
            Count = 0;
            timer = GetReadySeconds;

            RivalColor = PickRivalColor(gm.SelectedCarColor);
            rival.SetPaint(RivalColor);
            rival.PlaceOnGrid(RivalLane, startZ);
            HighwayTrafficDirector.Instance.Rival = rival;

            Place(startGate, startZ + NoseM);
            Place(finishGate, startZ + NoseM + LengthMetres);

            car.Hold = VRCarController.RaceHold.Grid;
            gm.RunClockHeld = true;
            SetPhase(RacePhase.Countdown);
        }

        private static void Place(RaceGate gate, float z)
        {
            gate.transform.position = new Vector3(0f, 0f, z);
            gate.gameObject.SetActive(true);
            gate.Clear();
        }

        private void Clear()
        {
            Phase = RacePhase.Idle;
            if (car != null) car.Hold = VRCarController.RaceHold.None;
            if (rival == null) return;
            if (HighwayTrafficDirector.Instance != null) HighwayTrafficDirector.Instance.Rival = null;
            rival.gameObject.SetActive(false);
            startGate.gameObject.SetActive(false);
            finishGate.gameObject.SetActive(false);
        }

        // The rival must never look like the player's own car
        private static Color PickRivalColor(Color playerColor)
        {
            Color.RGBToHSV(playerColor, out float hue, out float saturation, out _);
            bool reddish = saturation > 0.35f && (hue < 0.1f || hue > 0.88f);
            return reddish ? RivalYellow : RivalRed;
        }

        private void FixedUpdate()
        {
            if (Phase == RacePhase.Idle || gm.CurrentState != GameState.Playing) return;
            float dt = Time.fixedDeltaTime;
            rival.Tick(dt);

            switch (Phase)
            {
                case RacePhase.Countdown:
                    CountDown(dt);
                    break;
                case RacePhase.Racing:
                    RaceTime += dt;
                    PlayerMetres = Mathf.Max(0f, car.transform.position.z - startZ);
                    RivalMetres = Mathf.Max(0f, rival.PosZ - startZ);
                    if (PlayerMetres >= LengthMetres || RivalMetres >= LengthMetres) Finish();
                    break;
                case RacePhase.Finished:
                    timer -= dt;
                    if (timer > 0f) break;
                    Phase = RacePhase.Idle;
                    gm.FinishRace(Outcome == RaceOutcome.Won, DistanceKm);
                    break;
            }
        }

        private void CountDown(float dt)
        {
            timer -= dt;
            if (timer > 0f) return;
            timer += 1f;
            Count = Count == 0 ? 3 : Count - 1;
            if (Count > 0)
            {
                startGate.SetLights(4 - Count, false);
                Play(beep, 0.7f);
                return;
            }
            startGate.SetLights(0, true);
            Play(go, 0.8f);
            car.Hold = VRCarController.RaceHold.None;
            gm.RunClockHeld = false;
            rival.Launch();
            SetPhase(RacePhase.Racing);
        }

        private void Finish()
        {
            // Both may cross within one step: then the one that got further was first
            bool won = PlayerMetres >= RivalMetres;
            float behind = LengthMetres - Mathf.Min(PlayerMetres, RivalMetres);
            float behindSpeed = won ? rival.SpeedMs : Mathf.Abs(car.CurrentSpeedKmh) / 3.6f;
            FinishGapSeconds = Mathf.Max(0f, behind) / Mathf.Max(8f, behindSpeed);
            Outcome = won ? RaceOutcome.Won : RaceOutcome.Lost;
            timer = RollOutSeconds;
            car.Hold = VRCarController.RaceHold.CoolDown;
            rival.CoolDown();
            if (won) finishGate.Celebrate();
            Play(won ? win : lose, 0.7f);
            SetPhase(RacePhase.Finished);
        }

        /// <summary>The run ends in a crash. Before the finish that loses the race.</summary>
        public void NotifyCrash()
        {
            if (Phase == RacePhase.Idle) return;
            if (Phase != RacePhase.Finished) Outcome = RaceOutcome.Crashed;
            Phase = RacePhase.Idle;
        }

        private void SetPhase(RacePhase phase)
        {
            Phase = phase;
            PhaseChanged?.Invoke();
        }

        // --- Sounds ---

        private const int SampleRate = 22050;

        private void Play(AudioClip clip, float volume) => sound.PlayOneShot(clip, volume * GameSettings.EffectsVolume.Value);

        private static AudioClip Tone(string clipName, float seconds, float decay, params float[] frequencies)
        {
            var data = new float[Mathf.RoundToInt(SampleRate * seconds)];
            foreach (float f in frequencies) AddNote(data, 0f, seconds, f, 0.5f / frequencies.Length, decay);
            return ToClip(clipName, data);
        }

        private static AudioClip Melody(string clipName, params float[] notes)
        {
            const float step = 0.16f, last = 0.9f;
            var data = new float[Mathf.RoundToInt(SampleRate * (step * notes.Length + last))];
            for (int i = 0; i < notes.Length; i++)
            {
                float length = i == notes.Length - 1 ? last : step * 1.6f;
                AddNote(data, i * step, length, notes[i], 0.34f, 1.6f);
                AddNote(data, i * step, length, notes[i] * 0.5f, 0.16f, 1.6f);
            }
            return ToClip(clipName, data);
        }

        private static void AddNote(float[] data, float at, float seconds, float frequency, float level, float decay)
        {
            int first = (int)(at * SampleRate), count = (int)(seconds * SampleRate);
            for (int i = 0; i < count && first + i < data.Length; i++)
            {
                float t = i / (float)SampleRate, k = i / (float)count;
                float envelope = Mathf.Clamp01(t * 200f) * Mathf.Pow(1f - k, decay);
                float phase = 2f * Mathf.PI * frequency * t;
                data[first + i] += (Mathf.Sin(phase) + 0.35f * Mathf.Sin(phase * 2f) + 0.15f * Mathf.Sin(phase * 3f)) * envelope * level;
            }
        }

        private static AudioClip ToClip(string clipName, float[] data)
        {
            var clip = AudioClip.Create(clipName, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
