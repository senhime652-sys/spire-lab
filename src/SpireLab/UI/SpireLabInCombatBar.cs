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
        dock.OffsetBottom = 136;
        dock.GrowHorizontal = Control.GrowDirection.Begin;

        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Panel(new Color("161A20EE"), RowBorderColor, 8, 4));
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 7);
        panel.AddChild(row);
        dock.AddChild(panel);

        var actions = new HBoxContainer { Visible = false };
        actions.AddThemeConstantOverride("separation", 7);
        row.AddChild(actions);
        row.AddChild(Chip(Text("实验室 ▸", "Spire Lab ▸"), () => actions.Visible = !actions.Visible, compact: true));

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

        var navigation = new[]
        {
            AddAction(actions, Text("同种子重试", "Same Seed"), () => SpireLabLauncher.TryAgain(freshSeed: false)),
            AddAction(actions, Text("换种子重试", "New Seed"), () => SpireLabLauncher.TryAgain(freshSeed: true)),
            AddAction(actions, Text("返回实验室", "Return to Lab"), () => SpireLabLauncher.ReturnToMenu(openLab: true))
        };

        Player? player = LocalContext.GetMe(RunManager.Instance.DebugOnlyGetState());
        var stateLabel = MakeLabel("", 18, StsColors.gold);
        var adapterActions = new List<Button>();
        ISpireLabCharacterAdapter? adapter = player != null ? SpireLabAdapterRegistry.FindForPlayer(player) : null;
        if (player != null && adapter != null)
        {
            row.AddChild(stateLabel);
            foreach (SpireLabCombatAction action in adapter.GetCombatActions(player))
            {
                SpireLabCombatAction captured = action;
                adapterActions.Add(AddAction(actions, Text(captured.LabelZh, captured.LabelEn), () => captured.Execute(player)));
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
                button.Disabled = unavailable || !player.Creature.IsAlive || CombatManager.Instance.PlayerActionsDisabled;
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
