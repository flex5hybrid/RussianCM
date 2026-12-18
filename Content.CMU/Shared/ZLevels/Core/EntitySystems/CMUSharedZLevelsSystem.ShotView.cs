using System.Numerics;

namespace Content.Shared.CMU14.ZLevels.Core.EntitySystems;

public abstract partial class CMUSharedZLevelsSystem
{
    public int GetOpenUpperShotViewDepth(EntityUid map, Vector2 position, int maxDepth)
    {
        var depth = 0;
        while (depth < maxDepth && TryMapUp(map, out var next))
        {
            // Preserve the adjacent view used by ladders and look-up. Subsequent passes require open decks.
            if (depth != 0 && !IsZShotPathOpen(next.Value.Owner, position, position, blockRoofs: true))
                break;

            map = next.Value.Owner;
            depth++;
        }

        return depth;
    }

    public bool HasClearZShotColumn(EntityUid map, int offset, Vector2 position)
    {
        var step = Math.Sign(offset);
        var current = map;
        for (var depth = step; step != 0 && Math.Abs(depth) <= Math.Abs(offset); depth += step)
        {
            if (!TryMapOffset(map, depth, out var next))
                return false;

            if (!IsZShotPathOpen(step > 0 ? next.Value.Owner : current, position, position, blockRoofs: true))
                return false;

            current = next.Value.Owner;
        }

        return true;
    }
}
