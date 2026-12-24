using AuxPulse.Data;

namespace AuxPulse.Core;

public readonly record struct FeatureKey(uint DeviceIndex, uint FeatureIndex, OutputKind Kind);

public sealed record ToyFeature(uint DeviceIndex, string DeviceName, uint FeatureIndex, OutputKind Kind, string Description, int StepCount)
{
    public FeatureKey Key => new(DeviceIndex, FeatureIndex, Kind);
}

public sealed record OutputCommand(ToyFeature Feature, double Level, uint DurationMs);

public static class Routing
{
    public static bool Includes(ToyRoute? route, ToyFeature feature)
    {
        if (route is null)
        {
            return true;
        }

        if (route.Kinds.Count > 0 && !route.Kinds.Contains(feature.Kind))
        {
            return false;
        }

        if (route.AllToys)
        {
            return true;
        }

        return route.DeviceNames.Any(name => string.Equals(name, feature.DeviceName, StringComparison.OrdinalIgnoreCase));
    }
}
