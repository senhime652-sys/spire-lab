using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;
using SpireLab.Adapters;
using SpireLab.Core;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.UI;

[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom._Ready))]
internal static class SpireLabInCombatBar
{
    private const string BarName = "SpireLabInCombatBar";

    private static void Postfix(NCombatRoom __instance)
    {
        if (!SpireLabRunRegistry.IsCurrentRunLab() || __instance.GetNodeOrNull(BarName) != null)
        {
            return;
        }
        try
        {
            Attach(__instance);
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not attach combat controls: {error}");
        }
    }

    private static void Attach(NCombatRoom room)
    {
        var dock = new HBoxContainer { Name = BarName, Alignment = BoxContainer.AlignmentMode.End, MouseFilter = Control.MouseFilterEnum.Ignore };
        dock.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        dock.OffsetLeft = 20;
        dock.OffsetRight = -24;
        dock.OffsetTop = 102;
        dock.OffsetBottom = 240;
        dock.GrowHorizontal = Control.GrowDirection.Begin;
        dock.GrowVertical = Control.GrowDirection.End;

        var panel = new PanelContainer { SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        panel.AddThemeStyleboxOverride("panel", Panel(new Color("161A20EE"), RowBorderColor, 8, 4));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 7);
        panel.AddChild(row);
        dock.AddChild(panel);

        var actions = new VBoxContainer { Visible = false };
        actions.AddThemeConstantOverride("separation", 5);
        row.AddChild(actions);

        var sandboxRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        sandboxRow.AddThemeConstantOverride("separation", 6);
        actions.AddChild(sandboxRow);

        var navRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        navRow.AddThemeConstantOverride("separation", 6);
        actions.AddChild(navRow);

        Button toggleBtn = null!;
        toggleBtn = Chip(Text("实验室 ▸", "Spire Lab ▸"), () =>
        {
            actions.Visible = !actions.Visible;
            toggleBtn.Text = actions.Visible ? Text("实验室 ▾", "Spire Lab ▾") : Text("实验室 ▸", "Spire Lab ▸");
        }, compact: true);
        toggleBtn.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        row.AddChild(toggleBtn);

        Label message = MakeLabel("", 18, StsColors.gold);
        message.Visible = false;
        actions.AddChild(message);

        bool busy = false;
        async Task Activate(Func<Task> action)
        {
            if (busy)
            {
                return;
            }
            busy = true;
            message.Hide();
            try
            {
                await action();
            }
            catch (Exception error)
            {
                Log.Error($"[SpireLab] Combat control failed: {error}");
                if (GodotObject.IsInstanceValid(message))
                {
                    message.Text = Text("操作未完成，请查看日志。", "Action failed. See the game log.");
                    message.Show();
                }
            }
            finally
            {
                busy = false;
            }
        }

        Button AddAction(Container host, string label, Func<Task> action)
        {
            Button button = Chip(label, () => TaskHelper.RunSafely(Activate(action)), compact: true);
            host.AddChild(button);
            return button;
        }

        Player? player = LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState());

        Button invincibleBtn = Chip("", () =>
        {
            SpireLabCombatCheats.ToggleInvincible();
        }, compact: true);
        sandboxRow.AddChild(invincibleBtn);

        Button infiniteEnergyBtn = Chip("", () =>
        {
            SpireLabCombatCheats.ToggleInfiniteEnergy(player);
        }, compact: true);
        sandboxRow.AddChild(infiniteEnergyBtn);

        var drawSpin = new SpinBox
        {
            MinValue = 1,
            MaxValue = 10,
            Value = 1,
            Step = 1,
            CustomMinimumSize = new Vector2(68, 34),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        StyleField(drawSpin.GetLineEdit());
        sandboxRow.AddChild(drawSpin);

        Button drawBtn = AddAction(sandboxRow, Text("抽牌", "Draw"), () =>
        {
            if (player == null)
            {
                return Task.CompletedTask;
            }
            return SpireLabCombatCheats.DrawCardsAsync(player, Math.Clamp((int)drawSpin.Value, 1, 10));
        });

        Button addCardBtn = Chip(Text("+ 加卡", "+ Card"), () =>
        {
            if (player != null)
            {
                SpireLabInCombatCardPicker.Open(room, player);
            }
        }, compact: true);
        sandboxRow.AddChild(addCardBtn);

        var navigation = new[]
        {
            AddAction(navRow, Text("同种子重试", "Same Seed"), () => SpireLabLauncher.TryAgain(freshSeed: false)),
            AddAction(navRow, Text("换种子重试", "New Seed"), () => SpireLabLauncher.TryAgain(freshSeed: true)),
            AddAction(navRow, Text("返回实验室", "Return to Lab"), () => SpireLabLauncher.ReturnToMenu(openLab: true))
        };

        var stateLabel = MakeLabel("", 18, StsColors.gold);
        stateLabel.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
        var adapterActions = new List<Button>();
        ISpireLabCharacterAdapter? adapter = player != null ? SpireLabAdapterRegistry.FindForPlayer(player) : null;
        if (player != null && adapter != null)
        {
            row.AddChild(stateLabel);
            foreach (SpireLabCombatAction action in adapter.GetCombatActions(player))
            {
                SpireLabCombatAction captured = action;
                adapterActions.Add(AddAction(navRow, Text(captured.LabelZh, captured.LabelEn), () => captured.Execute(player)));
            }
        }
        else
        {
            stateLabel.Free();
        }

        void Refresh()
        {
            bool live = SpireLabRunRegistry.IsCurrentRunLab() && CombatManager.Instance.IsInProgress;
            dock.Visible = live && NModalContainer.Instance?.OpenModal == null;
            bool unavailable = !live || busy || SpireLabLauncher.IsLaunching ||
                SpireLabLauncher.IsReturningToMenu || CthunReflectionAdapter.IsMutatingCombat;
            bool combatActionBlocked = unavailable || player == null || !player.Creature.IsAlive || CombatManager.Instance.PlayerActionsDisabled;

            invincibleBtn.Text = SpireLabCombatCheats.Invincible
                ? Text("● 无敌: 开", "● God: ON")
                : Text("无敌: 关", "God: OFF");
            infiniteEnergyBtn.Text = SpireLabCombatCheats.InfiniteEnergy
                ? Text("● 无限费: 开", "● Inf Energy: ON")
                : Text("无限费: 关", "Inf Energy: OFF");
            invincibleBtn.Disabled = unavailable;
            infiniteEnergyBtn.Disabled = unavailable;
            drawBtn.Disabled = combatActionBlocked;
            drawSpin.Editable = !combatActionBlocked;
            addCardBtn.Disabled = combatActionBlocked;

            if (live && SpireLabCombatCheats.InfiniteEnergy && player != null && player.Creature.IsAlive)
            {
                SpireLabCombatCheats.EnsureMinimumEnergy(player);
            }

            foreach (Button button in navigation)
            {
                button.Disabled = unavailable;
            }
            if (adapter == null || player == null)
            {
                return;
            }

            foreach (Button button in adapterActions)
            {
                button.Disabled = combatActionBlocked;
            }
            if (!live || SpireLabLauncher.IsLaunching || SpireLabLauncher.IsReturningToMenu || !player.Creature.IsAlive)
            {
                return;
            }

            try
            {
                bool chinese = MegaCrit.Sts2.Core.Localization.LocManager.Instance.Language is "zhs" or "zht";
                string? statusText = adapter.GetCombatStatusText(player, chinese);
                stateLabel.Visible = !string.IsNullOrEmpty(statusText);
                if (!string.IsNullOrEmpty(statusText))
                {
                    stateLabel.Text = statusText;
                }
            }
            catch (Exception error)
            {
                Log.Error($"[SpireLab] Could not read combat status from adapter '{adapter.AdapterId}': {error}");
                foreach (Button button in adapterActions)
                {
                    button.Hide();
                }
                adapterActions.Clear();
                stateLabel.Hide();
            }
        }

        var timer = new Godot.Timer { WaitTime = 0.15, Autostart = true };
        timer.Timeout += Refresh;
        dock.AddChild(timer);
        room.AddChildSafely(dock);
        Refresh();
    }
}
