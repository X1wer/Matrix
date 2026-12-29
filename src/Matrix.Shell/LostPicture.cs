// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media;

namespace Matrix.Shell;

/// <summary>
/// WPF draws all windows of a program on one thread of its own. When that gives up (a driver or the memory of the graphics card fails, or Windows has no handles left), nothing is drawn any
/// more until the program ends: the windows stay as they were or turn white, and every attempt throws again. The program itself goes on, but nobody can see it, not even a question.
/// </summary>
internal static class LostPicture
{
    private const int RenderThreadFailure = unchecked((int)0x88980406);

    /// <summary>The error says that nothing can be drawn any more, and trying once more says the same.</summary>
    public static bool IsMeantBy(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException)
        {
            if (x.HResult == RenderThreadFailure || x is OutOfMemoryException or InvalidOperationException or COMException && x.StackTrace is { } from
                && (from.Contains("System.Windows.Media.Composition.DUCE.", StringComparison.Ordinal) || from.Contains("System.Windows.Media.MediaContext.Notify", StringComparison.Ordinal)))
            {
                return IsDrawn() != true;
            }
        }
        return false;
    }

    /// <summary>
    /// Asks the thread that draws for an answer (which takes as long as it is busy with the last picture): false when it gives none any more, null when it cannot be asked. Without asking,
    /// nobody may notice for long: what is typed goes wrong silently, only a window that opens or gets another size throws. There is no public way to ask.
    /// </summary>
    public static bool? IsDrawn()
    {
        try
        {
            if (Kind?.GetProperty("CurrentMediaContext", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is not { } context || Ask is null)
            {
                return null;
            }
            Ask.Invoke(context, null);
            return true;
        }
        catch (TargetInvocationException)
        {
            return false;
        }
    }

    private static readonly Type? Kind = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext");

    private static readonly MethodInfo? Ask = Kind?.GetMethod("CompleteRender", BindingFlags.NonPublic | BindingFlags.Instance, []);
}
