namespace BetterFbt.Geometry;

/// <summary>Body parts that a tracker can drive.</summary>
public enum BodyPart
{
    Hips, Chest, LeftFoot, RightFoot, LeftElbow, RightElbow, LeftKnee, RightKnee
}

public static class BodyParts
{
    public static readonly BodyPart[] All = Enum.GetValues<BodyPart>();

    /// <summary>Name for the user.</summary>
    public static string Name(this BodyPart part) => part switch
    {
        BodyPart.Hips => "Hips",
        BodyPart.Chest => "Chest",
        BodyPart.LeftFoot => "Left foot",
        BodyPart.RightFoot => "Right foot",
        BodyPart.LeftElbow => "Left elbow",
        BodyPart.RightElbow => "Right elbow",
        BodyPart.LeftKnee => "Left knee",
        BodyPart.RightKnee => "Right knee",
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    };

    public static Bone ToBone(this BodyPart part) => part switch
    {
        BodyPart.Hips => Bone.Hips,
        BodyPart.Chest => Bone.Chest,
        BodyPart.LeftFoot => Bone.LeftFoot,
        BodyPart.RightFoot => Bone.RightFoot,
        BodyPart.LeftElbow => Bone.LeftLowerArm,
        BodyPart.RightElbow => Bone.RightLowerArm,
        BodyPart.LeftKnee => Bone.LeftLowerLeg,
        BodyPart.RightKnee => Bone.RightLowerLeg,
        _ => throw new ArgumentOutOfRangeException(nameof(part)),
    };
}
