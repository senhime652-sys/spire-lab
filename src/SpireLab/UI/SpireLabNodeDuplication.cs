/*
Adapted from STS2Dojo/STS2DojoCode/DojoNodeDuplication.cs (f13dd9b).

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

namespace SpireLab.UI;

// Scene-unique names on a duplicate must resolve within its own subtree.
public static class SpireLabNodeDuplication
{
    internal const int WithoutSignals = (int)(Node.DuplicateFlags.Groups | Node.DuplicateFlags.Scripts);

    /// <summary>Re-points every descendant's <c>Owner</c> at <paramref name="root"/> itself — matching what
    /// scene instantiation does (every node in a <c>.tscn</c> is owned by that scene's root, regardless of
    /// depth) — so <c>%Name</c> lookups anywhere in the subtree resolve once it enters the tree.</summary>
    public static void ReownRecursively(Node root) => ReownRecursively(root, root);

    private static void ReownRecursively(Node node, Node owner)
    {
        foreach (Node child in node.GetChildren())
        {
            child.Owner = owner;
            ReownRecursively(child, owner);
        }
    }
}
