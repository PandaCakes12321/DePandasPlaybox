namespace Plappy4ALL.Library;

/// <summary>Checks the number of bone and float slots a clip needs against the drawn skeleton.</summary>
internal static class BoneFit
{
    public static bool Fits(int requiredBones, int requiredFloats, int availableBones, int availableFloats) =>
        requiredBones >= 0 && requiredFloats >= 0 && availableBones > 0 && availableFloats >= 0 &&
        requiredBones <= availableBones && requiredFloats <= availableFloats;
}
