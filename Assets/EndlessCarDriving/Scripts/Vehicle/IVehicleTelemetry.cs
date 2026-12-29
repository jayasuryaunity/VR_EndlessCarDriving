using System;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>What the effects and the engine sound need to know about the car they belong to: the player's or the race rival's.</summary>
    public interface IVehicleTelemetry
    {
        float CurrentSpeedKmh { get; }
        float CurrentRpm { get; }
        float CurrentThrottle { get; }
        bool IsNitroActive { get; }

        /// <summary>Old gear, new gear, and whether it was a downshift.</summary>
        event Action<int, int, bool> OnGearShifted;
    }
}