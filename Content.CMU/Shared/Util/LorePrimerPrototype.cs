using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared.CMU14.util;
[Prototype]
public sealed partial class LorePrimerPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

        [DataField("KnowledgeLevelsGovforThreat", required: false)]
        public Dictionary<string, int>? KnowledgeLevels { get; private set; }
        // randomly select a level
        [DataField("planetText", required: false)]
        public string? PlanetText { get; private set; }

        /// <summary>Further paragraphs shown after <see cref="PlanetText"/>, each a locale key or plain text.</summary>
        [DataField("planetLines", required: false)]
        public List<string>? PlanetLines { get; private set; }

        /// <summary>A picture of the planet shown above the planet primer.</summary>
        [DataField("planetImage", required: false)]
        public SpriteSpecifier? PlanetImage { get; private set; }

        /// <summary>Logos (the colony's owners and the like) shown in a row under the planet picture.</summary>
        [DataField("planetLogos", required: false)]
        public List<SpriteSpecifier>? PlanetLogos { get; private set; }


        [DataField("PlatoonInfo", required: false)]
        public string? PlatoonInfo { get; private set; }



        [DataField("threattext", required: false)]
        public string? ThreatText { get; private set; }


}

