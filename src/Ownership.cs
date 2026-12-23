using System;

namespace ChiprBlueprintIndicators
{
    internal enum Indicator
    {
        Unknown,
        Owned,
        New
    }

    internal static class Ownership
    {
        internal static Indicator Classify(bool validRecipe, bool? uploaded, bool? levelReward)
        {
            if (!validRecipe)
                return Indicator.Unknown;
            if (uploaded == true || levelReward == true)
                return Indicator.Owned;
            if (uploaded == false && levelReward == false)
                return Indicator.New;
            return Indicator.Unknown;
        }

        internal static string Format(string original, Indicator indicator, bool compact)
        {
            switch (indicator)
            {
                case Indicator.Owned: return Prefix("#84CF38", compact ? "[+]" : "[OWNED]", original);
                case Indicator.New: return Prefix("#EACB50", compact ? "[!]" : "[NEW]", original);
                case Indicator.Unknown: return Prefix("#C5C5C5", "[?]", original);
                default: throw new ArgumentOutOfRangeException(nameof(indicator));
            }
        }

        private static string Prefix(string color, string token, string original) =>
            "<color=" + color + ">" + token + "</color> " + original;
    }
}
