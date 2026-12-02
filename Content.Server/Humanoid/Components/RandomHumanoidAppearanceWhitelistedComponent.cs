using System.Collections.Generic;
using Content.Shared.Humanoid;
using Robust.Shared.Serialization;

namespace Content.Server.Humanoid.Components
{
    [RegisterComponent]
    public sealed partial class RandomHumanoidAppearanceWhitelistedComponent : Component
    {

        [DataField("allowedHairStyles")]
        public List<string>? AllowedHairStyles;


        [DataField("allowedMaleHairStyles")]
        public List<string>? AllowedMaleHairStyles;


        [DataField("allowedFemaleHairStyles")]
        public List<string>? AllowedFemaleHairStyles;


        [DataField("allowedHairColorsHex")]
        public List<string>? AllowedHairColorsHex;


        [DataField("allowedBeardStyles")]
        public List<string>? AllowedBeardStyles;

        [DataField("allowedBeardColorsHex")]
        public List<string>? AllowedBeardColorsHex;


        [DataField("allowedEyeColorsHex")]
        public List<string>? AllowedEyeColorsHex;


        [DataField("beardChance")]
        public float BeardChance;

        // CMU14 start: fixed characters (Professor Van Bandolier) need a set sex, skin tone and age.
        /// <summary>Forces the sex (and matching gender, voice and name) before the hair is picked.</summary>
        [DataField]
        public Sex? Sex;

        /// <summary>Skin colours to pick from; snapped to the closest tone the species allows.</summary>
        [DataField]
        public List<string>? AllowedSkinColorsHex;

        [DataField]
        public int? Age;
        // CMU14 end
    }
}
