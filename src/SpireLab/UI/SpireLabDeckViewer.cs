/*
Adapted from STS2Dojo/STS2DojoCode/DojoDeckViewer.cs (f13dd9b).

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

using MegaCrit.Sts2.Core.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;

namespace SpireLab.UI;

// Hosts the stock card grid and inspector from the main menu, where run capstones do not exist.
public static class SpireLabDeckViewer
{
    private static readonly AccessTools.FieldRef<NDeckViewScreen, Player> PlayerField =
        AccessTools.FieldRefAccess<NDeckViewScreen, Player>("_player");

    // The normal run top bar occludes the deck grid's top fade.
    private const string TopBarSlateTexturePath =
        "res://images/atlases/ui_atlas.sprites/top_bar/top_bar.tres";

    // This sibling index belongs to the persistent game scene and is scoped to the hosted viewer.
    private static Node? _raisedInspectionContainer;
    private static int _inspectionContainerOriginalIndex;

    // Only this viewer instance redirects the stock Back handler.
    internal static NDeckViewScreen? HostedScreen { get; private set; }

    // Build a separate display player and host the unmodified game scene.
    public static bool TryOpen(
        ModelId characterId, IReadOnlyList<SerializableCard> deck, Action onClosed, out string? error)
    {
        NDeckViewScreen? screen = null;
        NModalContainer? modalContainer = null;
        try
        {
            CharacterModel? character = ModelDb.GetByIdOrNull<CharacterModel>(characterId);
            if (character == null)
            {
                error = SpireLabUi.Text("当前游戏中找不到此牌组的角色。", "This deck's character is unavailable.");
                return false;
            }

            modalContainer = NModalContainer.Instance;
            if (modalContainer == null || modalContainer.OpenModal != null)
            {
                error = SpireLabUi.Text("现在无法打开牌组。", "The deck viewer is unavailable right now.");
                return false;
            }

            if (deck.Count == 0)
            {
                error = SpireLabUi.Text("此牌组没有卡牌。", "This deck has no cards to show.");
                return false;
            }

            Player player = BuildDisplayPlayer(character, deck);

            // The deck-view scene is only preloaded for combat; at the main menu AssetCache falls back to
            // a synchronous ResourceLoader.Load (logging "Asset not cached"), which is fine here.
            screen = PreloadManager.Cache
                .GetScene(SceneHelper.GetScenePath("screens/deck_view_screen"))
                .Instantiate<NDeckViewScreen>();
            // _player must be set before the screen enters the tree: _EnterTree resolves the Deck pile
            // from it and _Ready reads the character's card-frame material.
            PlayerField(screen) = player;

            HostedScreen = screen;
            NDeckViewScreen owned = screen;
            screen.TreeExiting += () =>
            {
                if (ReferenceEquals(HostedScreen, owned))
                {
                    OnHostedScreenClosed();
                }
                onClosed();
            };
            modalContainer.Add(screen);
            AddTopBarBackdrop(screen);
            RaiseInspectionContainer();
            error = null;
            return true;
        }
        catch (Exception e)
        {
            Log.Error("[SpireLab] Could not open the deck viewer: " + e);
            if (screen != null && ReferenceEquals(modalContainer?.OpenModal, screen))
            {
                modalContainer!.ClearIfOpen(screen);
            }
            else
            {
                screen?.QueueFreeSafely();
            }
            OnHostedScreenClosed();
            error = SpireLabUi.Text("无法显示牌组，请检查卡牌或附魔是否可用。", "Could not display the deck. Check the cards and enchantments.");
            return false;
        }
    }

    internal static void OnHostedScreenClosed()
    {
        HostedScreen = null;
        NGame.Instance?.InspectCardScreen?.Close();
        RestoreInspectionContainer();
    }

    // The game normally renders card inspection above capstones but below modals.
    private static void RaiseInspectionContainer()
    {
        try
        {
            // GetInspectCardScreen() lazily creates the screen and parents it to %InspectionContainer;
            // its parent is exactly the container we need to raise. Harmless if the screen already existed.
            Node? container = NGame.Instance?.GetInspectCardScreen().GetParent();
            Node? ngame = container?.GetParent();
            if (container == null || ngame == null)
            {
                return;
            }

            _raisedInspectionContainer = container;
            _inspectionContainerOriginalIndex = container.GetIndex();
            ngame.MoveChild(container, -1); // -1 => last sibling => drawn above ModalContainer
        }
        catch (Exception e)
        {
            _raisedInspectionContainer = null;
            Log.Info("[SpireLab] Deck viewer: could not raise inspection container: " + e);
        }
    }

    private static void RestoreInspectionContainer()
    {
        Node? container = _raisedInspectionContainer;
        _raisedInspectionContainer = null;
        if (container == null || !GodotObject.IsInstanceValid(container))
        {
            return;
        }

        try
        {
            container.GetParent()?.MoveChild(container, _inspectionContainerOriginalIndex);
        }
        catch (Exception e)
        {
            Log.Info("[SpireLab] Deck viewer: could not restore inspection container: " + e);
        }
    }

    // Draw the native top bar slate across the card grid's top fade.
    private static void AddTopBarBackdrop(NDeckViewScreen screen)
    {
        try
        {
            var slate = new TextureRect
            {
                Name = "SpireLabDeckViewTopBarBg",
                Texture = PreloadManager.Cache.GetTexture2D(TopBarSlateTexturePath),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                // Nothing interactive lives under this strip; let scroll-wheel/drag pass through to the grid.
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            // Full-width, pinned to the top, ~100px tall + 1% overscan — matching NTopBar.BgImage.
            slate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
            slate.OffsetBottom = 100f;
            slate.Scale = new Vector2(1.01f, 1.01f);
            // Last child => drawn above CardGrid, occluding the murky top fade exactly as the run top bar does.
            screen.AddChild(slate);
        }
        catch (Exception e)
        {
            Log.Info("[SpireLab] Deck viewer: could not add top-bar backdrop: " + e);
        }
    }

    // This run state is only for rendering; it is never registered with RunManager.
    private static Player BuildDisplayPlayer(
        CharacterModel character, IReadOnlyList<SerializableCard> cards)
    {
        Player player = Player.CreateForNewRun(character, UnlockState.all, netId: 1uL);
        RunState runState = RunState.CreateForNewRun(
            new List<Player> { player },
            ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(),
            Array.Empty<ModifierModel>(),
            GameMode.Standard,
            isCustom: false,
            ascensionLevel: 0,
            SeedHelper.GetRandomSeed());

        player.Deck.Clear(silent: true);
        foreach (SerializableCard card in cards)
        {
            // Registration assigns the owner used by the card grid and detail view.
            CardModel loaded = runState.LoadCard(card, player);
            player.Deck.AddInternal(loaded, index: -1, silent: true);
        }
        player.Deck.InvokeCardAddFinished();
        return player;
    }
}

// Run-owned card views still use the normal capstone close path.
[HarmonyPatch(typeof(NCardsViewScreen), "OnReturnButtonPressed")]
public static class SpireLabDeckViewClosePatch
{
    public static bool Prefix(NCardsViewScreen __instance)
    {
        if (!ReferenceEquals(__instance, SpireLabDeckViewer.HostedScreen))
        {
            return true;
        }

        NModalContainer.Instance?.ClearIfOpen(__instance);
        return false;
    }
}

[HarmonyPatch(typeof(ActiveScreenContext), nameof(ActiveScreenContext.GetCurrentScreen))]
internal static class SpireLabDeckInspectContextPatch
{
    private static void Postfix(ref IScreenContext? __result)
    {
        if (__result != null && ReferenceEquals(__result, SpireLabDeckViewer.HostedScreen) &&
            NGame.Instance?.InspectCardScreen is { Visible: true } inspector)
        {
            __result = inspector;
        }
    }
}
