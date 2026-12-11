/*
Adapted from STS2Dojo/STS2DojoCode/DojoCompletionScreen.cs (f13dd9b).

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

using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Runs;
using SpireLab.Core;
using static SpireLab.UI.SpireLabUi;

namespace SpireLab.UI;

internal static class SpireLabCompletionScreen
{
    private const float PanelWidth = 720f;
    private const float PanelHeight = 570f;
    private const float BannerHeight = 78f;
    private static RunState? _shownRun;

    internal static void Show(bool won)
    {
        RunState? run = RunManager.Instance.DebugOnlyGetState();
        if (run == null || ReferenceEquals(_shownRun, run) || !SpireLabRunRegistry.IsLab(run) || NGame.Instance is not { } game)
        {
            return;
        }
        _shownRun = run;
        Callable.From(() =>
        {
            TaskHelper.RunSafely(ShowWhenReady(game, run, won));
        }).CallDeferred();
    }

    private static async Task ShowWhenReady(NGame game, RunState run, bool won)
    {
        try
        {
            NModalContainer? container = NModalContainer.Instance;
            while (IsSameRun(run) && (container?.OpenModal != null || SpireLabLauncher.IsLaunching))
            {
                await game.ToSignal(game.GetTree().CreateTimer(0.1), SceneTreeTimer.SignalName.Timeout);
            }
            container = NModalContainer.Instance;
            if (container != null && GodotObject.IsInstanceValid(container) && IsSameRun(run))
            {
                ShowModal(container, won);
            }
        }
        catch (Exception error)
        {
            Log.Error($"[SpireLab] Could not show combat results: {error}");
        }
        finally
        {
            if (ReferenceEquals(run, _shownRun))
            {
                _shownRun = null;
            }
        }
    }

    private static bool IsSameRun(RunState run) =>
        ReferenceEquals(RunManager.Instance.DebugOnlyGetState(), run) && !SpireLabLauncher.IsReturningToMenu;

    private static void ShowModal(NModalContainer container, bool won)
    {
        // The stock popup implements IScreenContext without introducing a mod script into Godot's
        // tooltip walk. The plain, full-screen Stop control owns tooltip and mouse handling.
        NGenericPopup screen = NGenericPopup.Create() ?? new NGenericPopup();
        try
        {
            RemoveAllChildren(screen);
            screen.Name = "SpireLabCompletionScreen";
            screen.MouseFilter = Control.MouseFilterEnum.Ignore;
            screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

            var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Stop };
            center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            screen.AddChild(center);
            VBoxContainer buttons = TryBuildRewardScreenChrome(center, won) ?? BuildPlainChrome(center, won);

            bool busy = false;
            Label message = WrappingLabel(18, StsColors.gold);
            var actionButtons = new List<Button>();
            void AddAction(string title, Func<Task> action)
            {
                Button button = Chip(title, () => TaskHelper.RunSafely(Activate(action)));
                button.CustomMinimumSize = new Vector2(0, 62);
                buttons.AddChild(button);
                actionButtons.Add(button);
            }

            async Task Activate(Func<Task> action)
            {
                if (busy)
                {
                    return;
                }
                busy = true;
                foreach (Button button in actionButtons)
                {
                    button.Disabled = true;
                }
                try
                {
                    await action();
                }
                catch (Exception error)
                {
                    Log.Error($"[SpireLab] Results action failed: {error}");
                    if (GodotObject.IsInstanceValid(message))
                    {
                        message.Text = Text("操作未完成。", "Action could not be completed.") + "\n" + error.Message;
                    }
                }
                finally
                {
                    busy = false;
                    if (GodotObject.IsInstanceValid(screen))
                    {
                        foreach (Button button in actionButtons)
                        {
                            button.Disabled = false;
                        }
                    }
                }
            }

            AddAction(Text("同种子重试", "Retry (Same Seed)"), () => SpireLabLauncher.TryAgain(freshSeed: false));
            AddAction(Text("换种子重试", "Retry (New Seed)"), () => SpireLabLauncher.TryAgain(freshSeed: true));
            AddAction(Text("返回实验室", "Return to Spire Lab"), () => SpireLabLauncher.ReturnToMenu(openLab: true));
            AddAction(Text("返回主菜单", "Main Menu"), () => SpireLabLauncher.ReturnToMenu(openLab: false));
            buttons.AddChild(message);

            container.Add(screen);
            BlockHoverTips(screen);
            actionButtons[0].GrabFocus();
        }
        catch
        {
            if (ReferenceEquals(container.OpenModal, screen))
            {
                container.ClearIfOpen(screen);
            }
            else
            {
                screen.QueueFreeSafely();
            }
            throw;
        }
    }

    private static VBoxContainer? TryBuildRewardScreenChrome(CenterContainer center, bool won)
    {
        NRewardsScreen? template = null;
        Control? panel = null;
        MegaLabel? header = null;
        try
        {
            template = PreloadManager.Cache.GetScene(SceneHelper.GetScenePath("screens/rewards_screen")).Instantiate<NRewardsScreen>();
            panel = template.GetNode<Control>("Rewards");
            var headerTemplate = template.GetNode<MegaLabel>("%HeaderLabel");
            header = (MegaLabel)headerTemplate.Duplicate(SpireLabNodeDuplication.WithoutSignals);
            SpireLabNodeDuplication.ReownRecursively(header);
            panel.GetParent().RemoveChild(panel);
            RemoveAllChildren(panel);
            panel.Modulate = Colors.White;
            panel.CustomMinimumSize = new Vector2(PanelWidth, PanelHeight);
            panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            PrepareHeader(header, won);
            header.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
            header.OffsetBottom = BannerHeight;
            panel.AddChild(header);

            var content = new MarginContainer();
            content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            content.OffsetTop = 95;
            SetMargins(content, 50, 25);
            panel.AddChild(content);
            VBoxContainer buttons = ButtonColumn();
            content.AddChild(buttons);
            center.AddChild(panel);
            return buttons;
        }
        catch (Exception error)
        {
            Log.Warn($"[SpireLab] Could not reuse rewards screen panel: {error.Message}");
            if (header != null && header.GetParent() == null)
            {
                header.Free();
            }
            if (panel != null && panel.GetParent() == null)
            {
                panel.Free();
            }
            return null;
        }
        finally
        {
            template?.Free();
        }
    }

    private static VBoxContainer BuildPlainChrome(CenterContainer center, bool won)
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(PanelWidth, PanelHeight) };
        panel.AddThemeStyleboxOverride("panel", Panel(new Color("161A20"), RowBorderColor, 12, 50));
        center.AddChild(panel);
        VBoxContainer buttons = ButtonColumn();
        panel.AddChild(buttons);
        MegaLabel header = Heading("", 42);
        PrepareHeader(header, won);
        buttons.AddChild(header);
        return buttons;
    }

    private static VBoxContainer ButtonColumn()
    {
        var buttons = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buttons.AddThemeConstantOverride("separation", 14);
        return buttons;
    }

    private static void PrepareHeader(MegaLabel label, bool won)
    {
        label.Visible = true;
        label.Modulate = Colors.White;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.CustomMinimumSize = new Vector2(0, BannerHeight);
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        label.SetTextAutoSize(won ? Text("战斗胜利", "Victory!") : Text("战斗失败", "Defeat"));
    }

    private static void BlockHoverTips(Node screen)
    {
        bool previous = NHoverTipSet.shouldBlockHoverTips;
        var tips = NGame.Instance?.HoverTipsContainer as CanvasItem;
        bool wasVisible = tips?.Visible == true;
        screen.TreeExiting += () =>
        {
            NHoverTipSet.shouldBlockHoverTips = previous;
            if (GodotObject.IsInstanceValid(tips))
            {
                tips!.Visible = wasVisible;
            }
        };
        NHoverTipSet.shouldBlockHoverTips = true;
        tips?.Hide();
        NHoverTipSet.Clear();
    }

    private static void RemoveAllChildren(Node frame)
    {
        foreach (Node child in frame.GetChildren())
        {
            frame.RemoveChild(child);
            child.Free();
        }
    }
}
