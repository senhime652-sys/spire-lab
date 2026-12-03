/*
Adapted from STS2Dojo/STS2DojoCode/DojoLoadoutApplier.cs (f13dd9b).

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

using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireLab.Core;

internal static class SpireLabLoadoutApplier
{
    internal static void Apply(RunState runState, Player player, SpireLabLoadoutPreset loadout)
    {
        // The run scene is created after the inventory has been rebuilt.
        player.Deck.Clear(silent: true);
        foreach (RelicModel relic in player.Relics.ToList())
        {
            player.RemoveRelicInternal(relic, silent: true);
        }
        foreach (PotionModel potion in player.Potions.ToList())
        {
            player.DiscardPotionInternal(potion, silent: true);
        }

        foreach (SerializableCard card in loadout.Deck)
        {
            // LoadCard registers the card and sets Owner.
            CardModel loaded = runState.LoadCard(card, player);
            player.Deck.AddInternal(loaded, index: -1, silent: true);
        }
        player.Deck.InvokeCardAddFinished();

        foreach (SerializableRelic relic in loadout.Relics)
        {
            // The preset carries any effects of obtaining a relic in its saved loadout.
            player.AddRelicInternal(RelicModel.FromSerializable(relic), index: -1, silent: true);
        }

        int slotDelta = loadout.MaxPotionSlots - player.MaxPotionCount;
        if (slotDelta > 0)
        {
            player.AddToMaxPotionCount(slotDelta);
        }
        else if (slotDelta < 0)
        {
            player.SubtractFromMaxPotionCount(-slotDelta);
        }

        foreach (SerializablePotion potion in loadout.Potions)
        {
            player.AddPotionInternal(PotionModel.FromSerializable(potion), slotIndex: potion.SlotIndex, silent: true);
        }

        player.Gold = loadout.Gold;
        player.Creature.SetMaxHpInternal(loadout.MaxHp);
        player.Creature.SetCurrentHpInternal(loadout.CurrentHp);
    }
}
