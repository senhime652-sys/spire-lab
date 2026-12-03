/*
Adapted from STS2Dojo/STS2DojoCode/Reconstruction/{DojoContentEligibility,LiveDojoContentResolver}.cs (f13dd9b).

MIT License

Copyright (c) 2026 carlineng

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
*/

using MegaCrit.Sts2.Core.Models;

namespace SpireLab.Core;

internal enum LabContentKind
{
    Character, Encounter, Card, Enchantment, Relic, Potion
}

internal interface ILabContentResolver
{
    bool CanResolve(ModelId id, LabContentKind kind);
}

internal readonly record struct MissingLabContent(ModelId Id, LabContentKind Kind);

internal sealed class LabContentEligibilityException(IReadOnlyList<MissingLabContent> missing)
    : Exception("Loadout refused. Missing content: " + string.Join(", ", missing.Select(item => $"{item.Kind} {item.Id}")))
{
    internal IReadOnlyList<MissingLabContent> MissingContent { get; } = missing;
}

internal static class SpireLabContentEligibility
{
    internal static void RequireEligible(SpireLabLoadoutPreset preset, ILabContentResolver resolver)
    {
        preset.ValidateValues();
        List<MissingLabContent> missing = [];
        AddIfMissing(SpireLabLoadoutPreset.ParseId(preset.CharacterId, "CHARACTER"), LabContentKind.Character, resolver, missing);
        AddIfMissing(SpireLabLoadoutPreset.ParseId(preset.EncounterId, "ENCOUNTER"), LabContentKind.Encounter, resolver, missing);
        foreach (var card in preset.Deck)
        {
            AddIfMissing(card.Id!, LabContentKind.Card, resolver, missing);
            if (card.Enchantment is { Id: { } enchantmentId })
            {
                AddIfMissing(enchantmentId, LabContentKind.Enchantment, resolver, missing);
            }
        }
        foreach (var relic in preset.Relics)
        {
            AddIfMissing(relic.Id!, LabContentKind.Relic, resolver, missing);
        }
        foreach (var potion in preset.Potions)
        {
            AddIfMissing(potion.Id!, LabContentKind.Potion, resolver, missing);
        }
        if (missing.Count > 0)
        {
            throw new LabContentEligibilityException(missing.Distinct().ToArray());
        }
    }

    private static void AddIfMissing(
        ModelId id, LabContentKind kind, ILabContentResolver resolver, ICollection<MissingLabContent> missing)
    {
        if (id.Category != kind.ToString().ToUpperInvariant() || !resolver.CanResolve(id, kind))
        {
            missing.Add(new MissingLabContent(id, kind));
        }
    }
}

internal sealed class LiveLabContentResolver : ILabContentResolver
{
    internal static readonly LiveLabContentResolver Instance = new();

    public bool CanResolve(ModelId id, LabContentKind kind) => kind switch
    {
        LabContentKind.Character => ModelDb.GetByIdOrNull<CharacterModel>(id) != null,
        LabContentKind.Encounter => ModelDb.GetByIdOrNull<EncounterModel>(id) != null,
        LabContentKind.Card => ModelDb.GetByIdOrNull<CardModel>(id) != null,
        LabContentKind.Enchantment => ModelDb.GetByIdOrNull<EnchantmentModel>(id) != null,
        LabContentKind.Relic => ModelDb.GetByIdOrNull<RelicModel>(id) != null,
        LabContentKind.Potion => ModelDb.GetByIdOrNull<PotionModel>(id) != null,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}
