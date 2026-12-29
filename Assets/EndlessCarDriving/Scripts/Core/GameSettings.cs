using System;
using UnityEngine;

namespace EndlessCarDriving.Core
{
    /// <summary>One setting with a few fixed choices, saved in PlayerPrefs.</summary>
    public sealed class ChoiceSetting
    {
        public readonly string Label;
        public readonly string[] Options;
        private readonly string key;
        private readonly int defaultValue;
        private int value;

        public ChoiceSetting(string key, string label, int defaultValue, params string[] options)
        {
            this.key = key;
            this.defaultValue = defaultValue;
            Label = label;
            Options = options;
            Load();
        }

        public int Value
        {
            get => value;
            set
            {
                int v = Mathf.Clamp(value, 0, Options.Length - 1);
                if (v == this.value) return;
                this.value = v;
                PlayerPrefs.SetInt(key, v);
                GameSettings.RaiseChanged();
            }
        }

        internal void Load() => value = Mathf.Clamp(PlayerPrefs.GetInt(key, defaultValue), 0, Options.Length - 1);
    }

    /// <summary>One setting on a slider, saved in PlayerPrefs.</summary>
    public sealed class SliderSetting
    {
        public readonly string Label;
        public readonly float Min, Max;
        private readonly string key;
        private readonly float defaultValue, step;
        private readonly Func<float, string> format;
        private float value;

        public SliderSetting(string key, string label, float defaultValue, float min, float max, float step, Func<float, string> format)
        {
            this.key = key;
            this.defaultValue = defaultValue;
            this.step = step;
            this.format = format;
            Label = label;
            Min = min;
            Max = max;
            Load();
        }

        public string Text => format(value);

        public float Value
        {
            get => value;
            set
            {
                float v = Snap(value);
                if (Mathf.Approximately(v, this.value)) return;
                this.value = v;
                PlayerPrefs.SetFloat(key, v);
                GameSettings.RaiseChanged();
            }
        }

        private float Snap(float v) => Mathf.Clamp(Mathf.Round(v / step) * step, Min, Max);
        internal void Load() => value = Snap(PlayerPrefs.GetFloat(key, defaultValue));
    }

    /// <summary>
    /// Everything the player can change in the settings wheel of the start menu. The game reads these values directly;
    /// Changed tells the parts that keep a copy to read them again.
    /// </summary>
    public static class GameSettings
    {
        private static readonly Func<float, string> Percent = v => $"{Mathf.RoundToInt(v * 100f)}%";
        private static readonly Func<float, string> Centimetres = v => $"{Mathf.RoundToInt(v * 100f):+0;-0;0} CM";

        // Audio
        public static readonly SliderSetting MasterVolume = new SliderSetting("EndlessVR_Set_Master", "MASTER VOLUME", 1f, 0f, 1f, 0.05f, Percent);
        public static readonly SliderSetting EngineVolume = new SliderSetting("EndlessVR_Set_Engine", "ENGINE SOUND", 1f, 0f, 1f, 0.05f, Percent);
        public static readonly SliderSetting EffectsVolume = new SliderSetting("EndlessVR_Set_Effects", "CRASH & EFFECTS", 1f, 0f, 1f, 0.05f, Percent);

        // Controls
        public static readonly ChoiceSetting Haptics = new ChoiceSetting("EndlessVR_Set_Haptics", "CONTROLLER VIBRATION", 2, "OFF", "LOW", "HIGH");
        public static readonly ChoiceSetting GasHand = new ChoiceSetting("EndlessVR_Set_GasHand", "GAS TRIGGER", 1, "LEFT HAND", "RIGHT HAND");
        public static readonly ChoiceSetting YButton = new ChoiceSetting("EndlessVR_Set_YButton", "Y BUTTON", 0, "GEAR UP", "OFF");

        // Comfort
        public static readonly ChoiceSetting Vignette = new ChoiceSetting("EndlessVR_Set_Vignette", "VIGNETTE", 1, "OFF", "LOW", "HIGH");
        public static readonly ChoiceSetting HorizonLock = new ChoiceSetting("EndlessVR_Set_HorizonLock", "HORIZON LOCK", 0, "ON", "OFF");
        public static readonly ChoiceSetting MotionBlur = new ChoiceSetting("EndlessVR_Set_MotionBlur", "MOTION BLUR", 0, "OFF", "ON");

        // Car
        public static readonly ChoiceSetting SteeringSide = new ChoiceSetting("EndlessVR_Set_SteerSide", "STEERING SIDE", 0, "LEFT", "RIGHT");
        public static readonly ChoiceSetting GearMode = new ChoiceSetting("EndlessVR_Set_GearMode", "GEAR MODE", 0, "AUTO", "MANUAL");
        public static readonly ChoiceSetting SteeringLock = new ChoiceSetting("EndlessVR_Set_SteerLock", "STEERING LOCK (TURNS)", 2, "360\u00B0", "540\u00B0", "720\u00B0");
        public static readonly SliderSetting SteeringSensitivity = new SliderSetting("EndlessVR_Set_SteerSens", "STEERING SENSITIVITY", 0.85f, 0.4f, 1.6f, 0.05f, v => $"{v:0.00}x");
        public static readonly SliderSetting SteeringWeight = new SliderSetting("EndlessVR_Set_SteerWeight", "STEERING GRIP & WEIGHT", 0.70f, 0.2f, 1f, 0.05f, Percent);
        public static readonly SliderSetting BrakeSensitivity = new SliderSetting("EndlessVR_Set_BrakeSens", "BRAKE FORCE", 0.55f, 0.25f, 1f, 0.05f, Percent);
        public static readonly ChoiceSetting DriftMode = new ChoiceSetting("EndlessVR_Set_DriftMode", "BRAKE & DRIFT ASSIST", 1, "GRIP", "REAL", "DRIFT");
        public static readonly SliderSetting SeatHeight = new SliderSetting("EndlessVR_Set_SeatHeight", "SEAT HEIGHT", 0f, -0.08f, 0.08f, 0.01f, Centimetres);
        public static readonly SliderSetting SeatForward = new SliderSetting("EndlessVR_Set_SeatForward", "SEAT FORWARD / BACK", 0f, -0.10f, 0.10f, 0.01f, Centimetres);

        // Graphics
        public static readonly ChoiceSetting Quality = new ChoiceSetting("EndlessVR_Set_Quality", "RENDER QUALITY", 2, "LOW", "MEDIUM", "HIGH");
        public static readonly ChoiceSetting Shadows = new ChoiceSetting("EndlessVR_Set_Shadows", "SHADOWS", 1, "OFF", "ON");
        public static readonly ChoiceSetting Mirrors = new ChoiceSetting("EndlessVR_Set_Mirrors", "MIRROR REFRESH", 1, "ECO", "FULL");
        public static readonly ChoiceSetting ShowFps = new ChoiceSetting("EndlessVR_Set_ShowFps", "SHOW FPS", 0, "OFF", "ON");

        // Units
        public static readonly ChoiceSetting SpeedUnits = new ChoiceSetting("EndlessVR_Set_SpeedUnit", "SPEED", 0, "KM/H", "MPH");
        public static readonly ChoiceSetting DistanceUnits = new ChoiceSetting("EndlessVR_Set_DistUnit", "DISTANCE", 0, "KM", "MILES");
        public static readonly ChoiceSetting TemperatureUnits = new ChoiceSetting("EndlessVR_Set_TempUnit", "TEMPERATURE", 0, "\u00B0C", "\u00B0F");

        private const float MilesPerKm = 0.621371f;

        public static event Action Changed;

        internal static void RaiseChanged() => Changed?.Invoke();

        // Without this, listeners of the last run would stay when the Editor plays without a domain reload
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForPlay()
        {
            Changed = null;
            foreach (var field in typeof(GameSettings).GetFields())
            {
                if (field.GetValue(null) is ChoiceSetting choice) choice.Load();
                else if (field.GetValue(null) is SliderSetting slider) slider.Load();
            }
        }

        public static void Save() => PlayerPrefs.Save();

        public static bool RightHandDrive => SteeringSide.Value == 1;
        public static bool ManualGears => GearMode.Value == 1;
        public static float SteeringLockDegrees => SteeringLock.Value == 0 ? 360f : (SteeringLock.Value == 1 ? 540f : 720f);

        // --- Units ---
        public static float Speed(float kmh) => SpeedUnits.Value == 1 ? kmh * MilesPerKm : kmh;
        public static string SpeedUnit => SpeedUnits.Value == 1 ? "MPH" : "KM/H";
        public static float Distance(float km) => DistanceUnits.Value == 1 ? km * MilesPerKm : km;
        public static string DistanceUnit => DistanceUnits.Value == 1 ? "MI" : "KM";
        public static string Temperature(float celsius) =>
            TemperatureUnits.Value == 1 ? $"{Mathf.RoundToInt(celsius * 1.8f + 32f)}\u00B0F" : $"{Mathf.RoundToInt(celsius)}\u00B0C";

        // --- Pedals and vibration ---
        /// <summary>Brake force share for a pedal position: gentle at first, and full pedal gives the chosen share.</summary>
        public static float BrakeShare(float pedal) => Mathf.Pow(Mathf.Clamp01(pedal), 1.5f) * BrakeSensitivity.Value;

        public static void Vibrate(float frequency, float amplitude, OVRInput.Controller controller)
        {
            float scale = Haptics.Value == 0 ? 0f : (Haptics.Value == 1 ? 0.45f : 1f);
            OVRInput.SetControllerVibration(frequency, amplitude * scale, controller);
        }
    }
}