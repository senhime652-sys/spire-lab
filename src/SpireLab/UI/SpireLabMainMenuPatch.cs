/*
Adapted from STS2Dojo/STS2DojoCode/DojoMainMenuPatch.cs (f13dd9b).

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

using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;

namespace SpireLab.UI;

// Clone the native settings control to keep the menu typography and animation.
[HarmonyPatch(typeof(NMainMenu), nameof(NMainMenu._Ready))]
public static class SpireLabMainMenuPatch
{
    // NMainMenu.MainMenuButtonFocused/Unfocused (the gold hover-reticle animation) are private — reflection
    // is the only way to hook our duplicated button into that same animation, since
    // NMainMenu.ConnectMainMenuTextButtonFocusLogic() already ran (over the buttons that existed before
    // this postfix) by the time this runs.
    private static readonly MethodInfo FocusedMethod = AccessTools.Method(typeof(NMainMenu), "MainMenuButtonFocused");
    private static readonly MethodInfo UnfocusedMethod = AccessTools.Method(typeof(NMainMenu), "MainMenuButtonUnfocused");

    // ReSharper disable once UnusedMember.Global
    public static void Postfix(NMainMenu __instance)
    {
        Control container = __instance.GetNode<Control>("MainMenuTextButtons");
        if (container.HasNode("SpireLabButton"))
        {
            return;
        }
        NMainMenuTextButton template = __instance.GetNode<NMainMenuTextButton>("MainMenuTextButtons/SettingsButton");

        var labButton = (NMainMenuTextButton)template.Duplicate(SpireLabNodeDuplication.WithoutSignals);
        labButton.Name = "SpireLabButton";

        // Must happen before the duplicate enters the tree — see SpireLabNodeDuplication's class docs. NButton's
        // ConnectSignals() (which NMainMenuTextButton inherits into) resolves a "%ControllerIcon" unique
        // name; without this, that lookup silently fails and the button can be left showing a stray
        // controller-hotkey icon.
        SpireLabNodeDuplication.ReownRecursively(labButton);

        // Set the label directly via the node tree (bypassing SetLocalization/LocString, which this mod has
        // no table entries for) — safe to do immediately, since Duplicate() copies the structural child tree
        // regardless of whether _Ready() has run on the duplicate yet.
        MegaLabel? labLabel = labButton.GetChild<MegaLabel>(0);
        if (labLabel != null)
        {
            labLabel.Text = SpireLabUi.Text("尖塔实验室", "Spire Lab");
        }

        container.AddChildSafely(labButton);

        // AddChildSafely appends at the end (after Quit); move it to sit right before Settings (i.e.
        // between Multiplayer/Timeline and Settings) instead. template IS the SettingsButton node, so its
        // current index is exactly the target slot.
        container.MoveChild(labButton, template.GetIndex());

        labButton.Visible = true;
        labButton.Enable();

        labButton.Released += _ =>
        {
            NGame? game = NGame.Instance;
            if (game != null)
            {
                NSpireLabScreen.Open(game);
            }
        };
        labButton.Focused += b => FocusedMethod.Invoke(__instance, new object[] { b });
        labButton.Unfocused += b => UnfocusedMethod.Invoke(__instance, new object[] { b });
    }
}
