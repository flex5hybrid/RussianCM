using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;

namespace Content.Shared.CMU14.ZLevels.Core.EntitySystems;

public abstract partial class CMUSharedZLevelsSystem
{
    public virtual bool PlayPredictedThroughOpenings(SoundSpecifier? sound, EntityUid source,
        EntityUid? user, AudioParams? audioParams = null)
    {
        return false;
    }

    public virtual bool PlayPredictedDirectlyAcrossZ(
        SoundSpecifier? sound,
        EntityUid source,
        EntityUid? user,
        int maxDepth = 1)
    {
        return false;
    }

    /// <summary>
    /// Projects an ordnance warning through the column with loss for each intervening surface.
    /// With blastRange, only the near field on an adjacent open level receives the dry attack.
    /// The combat report system owns the remaining paths. Server only.
    /// </summary>
    public virtual void ProjectOrdnanceAudioAcrossZ((EntityUid Entity, AudioComponent Component)? played, float? blastRange = null)
    {
    }
}
