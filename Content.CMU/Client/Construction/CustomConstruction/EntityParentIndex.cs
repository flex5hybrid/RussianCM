// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 wray-git
// SPDX-License-Identifier: AGPL-3.0-only
using System;
using System.Collections.Generic;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Construction.CustomConstruction;

/// <summary>
/// Searchable entity catalog and abstract-inclusive ancestry for the Mass Entity Editor and Z-Sync Lists.
/// </summary>
public sealed class EntityParentIndex
{
    /// <summary>(id, display name, lowercased "name id" haystack), sorted by name.</summary>
    public readonly List<(string Id, string Name, string Haystack)> All = new();

    /// <summary>entity id -> every ancestor prototype id (abstract included).</summary>
    public readonly Dictionary<string, HashSet<string>> Parents = new();

    /// <summary>parent id -> how many selectable entities inherit from it.</summary>
    public readonly Dictionary<string, int> ParentCounts = new();

    public static EntityParentIndex Build(IPrototypeManager prototypes)
    {
        var index = new EntityParentIndex();

        foreach (var proto in prototypes.EnumeratePrototypes<EntityPrototype>())
        {
            if (proto.Abstract || proto.HideSpawnMenu)
                continue;

            var name = string.IsNullOrEmpty(proto.Name) ? proto.ID : proto.Name;
            index.All.Add((proto.ID, name, $"{name} {proto.ID}".ToLowerInvariant()));

            var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var (parentId, _) in prototypes.EnumerateAllParents<EntityPrototype>(proto.ID))
                {
                    if (parents.Add(parentId))
                        index.ParentCounts[parentId] = index.ParentCounts.GetValueOrDefault(parentId) + 1;
                }
            }
            catch (Exception e)
            {
                Logger.GetSawmill("au14.massedit").Warning($"EnumerateAllParents failed for {proto.ID}: {e.Message}");
            }
            index.Parents[proto.ID] = parents;
        }

        index.All.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.InvariantCultureIgnoreCase));
        return index;
    }

    public bool HasAncestor(string id, string ancestorId) =>
        Parents.TryGetValue(id, out var parents) && parents.Contains(ancestorId);
}
