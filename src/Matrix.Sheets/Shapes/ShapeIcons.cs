// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
namespace Matrix.Sheets.Shapes;

/// <summary>
/// The program's own icons. All of them were drawn for it by numbers (icons.py, beside the other tools): none comes from a set of icons of somebody else. An icon is a few ways in a box of 100 by 100, in the
/// language of <see cref="ShapePresets"/>; holes go round the other way.
/// </summary>
public static class ShapeIcons
{
    private static readonly Lazy<(IReadOnlyList<(string Group, IReadOnlyList<string> Names)> Groups, Dictionary<string, List<string>> Ways)> Table = new(Load);

    private static readonly Dictionary<string, IReadOnlyList<ShapeWay>> Read = new(StringComparer.Ordinal);

    /// <summary>The names of the icons, by what they are about.</summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<string> Names)> Groups => Table.Value.Groups;

    public static bool Knows(string icon) => Table.Value.Ways.ContainsKey(icon);

    /// <summary>The outlines of an icon in a box of 100 by 100; null when there is none of that name.</summary>
    public static IReadOnlyList<ShapeWay>? WaysOf(string icon)
    {
        lock (Read)
        {
            return Read.TryGetValue(icon, out var known) ? known : Table.Value.Ways.TryGetValue(icon, out var ways) ? Read[icon] = ShapeGeometry.WaysOf(ways) : null;
        }
    }

    private static (IReadOnlyList<(string, IReadOnlyList<string>)>, Dictionary<string, List<string>>) Load()
    {
        var groups = new List<(string, IReadOnlyList<string>)>();
        var ways = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string>? names = null, now = null;
        foreach (var line in Text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.StartsWith('#'))
            {
                groups.Add((line[1..].Trim(), names = []));
            }
            else if (line.StartsWith(' '))
            {
                now!.Add(line.Trim());
            }
            else if (line.Length > 0)
            {
                names!.Add(line);
                ways.Add(line, now = []);
            }
        }
        return (groups, ways);
    }

    private const string Text = """
# people
house
 M 50 8 L 97 50 L 85 50 L 85 92 L 60 92 L 60 64 L 40 64 L 40 92 L 15 92 L 15 50 L 3 50 Z
person
 M 31 27 A 19 19 cd2 cd Z
 M 12 93 C 12 66 28 53 50 53 C 72 53 88 66 88 93 Z
people
 M 17 30 A 16 16 cd2 cd Z
 M 3 88 C 3 64 15 52 33 52 C 51 52 63 64 63 88 Z
 M 58 34 A 13 13 cd2 cd Z
 M 70 88 C 70 70 65 60 59 53 C 63 51 67 51 71 51 C 87 51 97 62 97 88 Z
baby
 M 8 52 A 42 42 cd2 cd Z M 15 52 A 35 35 cd2 -cd Z
 M 31 48 A 5 5 cd2 cd Z
 M 59 48 A 5 5 cd2 cd Z
 M 34 62 C 38 76 62 76 66 62 L 60 62 C 57 69 43 69 40 62 Z
 M 46 6 C 60 2 66 14 56 22 L 52 18 C 56 14 54 10 47 12 Z
heart
 M 50 91 C 20 66 5 50 5 32 C 5 18 16 9 28 9 C 38 9 46 15 50 24 C 54 15 62 9 72 9 C 84 9 95 18 95 32 C 95 50 80 66 50 91 Z
smile
 M 5 50 A 45 45 cd2 cd Z M 28 39 A 6 6 cd2 -cd Z M 60 39 A 6 6 cd2 -cd Z M 24 56 C 30 82 70 82 76 56 L 67 56 C 62 72 38 72 33 56 Z
bed
 M 5 24 L 14 24 L 14 84 L 5 84 Z
 M 14 58 L 95 58 L 95 72 L 14 72 Z
 M 86 72 L 95 72 L 95 84 L 86 84 Z
 M 17 46 A 9 9 cd2 cd Z
 M 38 45 A 7 7 cd2 cd4 L 88 38 A 7 7 tcd4 cd4 L 95 48 A 7 7 0 cd4 L 45 55 A 7 7 cd4 cd4 Z
key
 M 5 50 A 23 23 cd2 cd Z M 17 50 A 11 11 cd2 -cd Z
 M 50 44 L 96 44 L 96 70 L 85 70 L 85 56 L 76 56 L 76 66 L 65 66 L 65 56 L 50 56 Z
lock
 M 26 44 L 26 32 A 24 24 cd2 cd2 L 74 44 L 63 44 L 63 32 A 13 13 0 -cd2 L 37 44 Z
 M 14 53 A 7 7 cd2 cd4 L 79 46 A 7 7 tcd4 cd4 L 86 87 A 7 7 0 cd4 L 21 94 A 7 7 cd4 cd4 Z M 50 58 A 7 7 tcd4 -cd4 A 7 7 cd2 -5400000 L 47 72 L 46 83 L 54 83 L 53 72 L 53 72 A 7 7 cd4 -5400000 A 7 7 0 -cd4 Z
bin
 M 12 16 L 88 16 L 88 25 L 12 25 Z
 M 38 16 L 38 8 L 62 8 L 62 16 L 55 16 L 55 14 L 45 14 L 45 16 Z
 M 19 30 L 81 30 L 76 94 L 24 94 Z M 37 84 L 43 84 L 42 40 L 35 40 Z M 57 84 L 63 84 L 65 40 L 58 40 Z
# contact
phone
 M 22 7 L 36 5 C 38 5 40 6 41 8 L 49 28 C 50 30 49 32 48 33 L 38 41 C 43 52 49 58 59 63 L 67 52 C 68 51 70 50 72 51 L 92 59 C 94 60 95 62 95 64 L 93 78 C 91 88 83 94 74 93 C 38 88 12 62 7 26 C 6 17 12 9 22 7 Z
mobile
 M 24 13 A 9 9 cd2 cd4 L 67 4 A 9 9 tcd4 cd4 L 76 87 A 9 9 0 cd4 L 33 96 A 9 9 cd4 cd4 Z M 31 77 L 69 77 L 69 15 L 31 15 Z M 45 87 A 5 5 cd2 -cd Z
mail
 M 6 20 L 94 20 L 50 55 Z
 M 5 27 L 34 50 L 5 76 Z
 M 95 27 L 95 76 L 66 50 Z
 M 39 54 L 50 63 L 61 54 L 93 81 L 7 81 Z
speech
 M 14 10 L 86 10 A 10 10 tcd4 cd4 L 96 62 A 10 10 0 cd4 L 46 72 L 24 93 L 27 72 L 14 72 A 10 10 cd4 cd4 L 4 20 A 10 10 cd2 cd4 Z M 22 41 A 6 6 cd2 -cd Z M 44 41 A 6 6 cd2 -cd Z M 66 41 A 6 6 cd2 -cd Z
bell
 M 50 6 A 6 6 tcd4 cd4 L 56 16 C 72 19 80 32 80 48 C 80 62 84 68 92 74 L 92 80 L 8 80 L 8 74 C 16 68 20 62 20 48 C 20 32 28 19 44 16 L 44 12 A 6 6 cd2 cd4 Z
 M 38 85 L 62 85 C 61 98 39 98 38 85 Z
computer
 M 5 17 A 5 5 cd2 cd4 L 90 12 A 5 5 tcd4 cd4 L 95 67 A 5 5 0 cd4 L 10 72 A 5 5 cd4 cd4 Z M 13 62 L 87 62 L 87 20 L 13 20 Z
 M 40 72 L 60 72 L 63 84 L 37 84 Z
 M 26 84 L 74 84 L 74 91 L 26 91 Z
camera
 M 34 14 L 66 14 L 73 26 L 90 26 A 6 6 tcd4 cd4 L 96 80 A 6 6 0 cd4 L 10 86 A 6 6 cd4 cd4 L 4 32 A 6 6 cd2 cd4 L 27 26 Z M 28 55 A 22 22 cd2 -cd Z
 M 34 55 A 16 16 cd2 cd Z M 42 55 A 8 8 cd2 -cd Z
# money
banknote
 M 3 24 L 97 24 L 97 76 L 3 76 Z M 20 32 L 80 32 A 9 9 cd2 -cd4 L 89 41 L 89 59 A 9 9 tcd4 -cd4 L 80 68 L 20 68 A 9 9 0 -cd4 L 11 59 L 11 41 A 9 9 cd4 -cd4 Z
 M 38 50 A 12 12 cd2 cd Z
coins
 M 6 44 A 5 5 cd2 cd4 L 47 39 A 5 5 tcd4 cd4 L 52 45 A 5 5 0 cd4 L 11 50 A 5 5 cd4 cd4 Z
 M 6 57 A 5 5 cd2 cd4 L 47 52 A 5 5 tcd4 cd4 L 52 58 A 5 5 0 cd4 L 11 63 A 5 5 cd4 cd4 Z
 M 6 70 A 5 5 cd2 cd4 L 47 65 A 5 5 tcd4 cd4 L 52 71 A 5 5 0 cd4 L 11 76 A 5 5 cd4 cd4 Z
 M 6 83 A 5 5 cd2 cd4 L 47 78 A 5 5 tcd4 cd4 L 52 84 A 5 5 0 cd4 L 11 89 A 5 5 cd4 cd4 Z
 M 56 18 A 5 5 cd2 cd4 L 89 13 A 5 5 tcd4 cd4 L 94 19 A 5 5 0 cd4 L 61 24 A 5 5 cd4 cd4 Z
 M 56 31 A 5 5 cd2 cd4 L 89 26 A 5 5 tcd4 cd4 L 94 32 A 5 5 0 cd4 L 61 37 A 5 5 cd4 cd4 Z
 M 56 44 A 5 5 cd2 cd4 L 89 39 A 5 5 tcd4 cd4 L 94 45 A 5 5 0 cd4 L 61 50 A 5 5 cd4 cd4 Z
 M 56 57 A 5 5 cd2 cd4 L 89 52 A 5 5 tcd4 cd4 L 94 58 A 5 5 0 cd4 L 61 63 A 5 5 cd4 cd4 Z
 M 56 70 A 5 5 cd2 cd4 L 89 65 A 5 5 tcd4 cd4 L 94 71 A 5 5 0 cd4 L 61 76 A 5 5 cd4 cd4 Z
 M 56 83 A 5 5 cd2 cd4 L 89 78 A 5 5 tcd4 cd4 L 94 84 A 5 5 0 cd4 L 61 89 A 5 5 cd4 cd4 Z
wallet
 M 78 24 L 78 14 L 14 14 A 9 9 tcd4 -cd4 L 5 80 A 9 9 cd2 -cd4 L 95 89 L 95 32 L 14 32 A 4 4 cd4 cd2 Z M 70 60 A 7 7 cd2 cd Z
cart
 M 3 10 L 19 10 L 23 22 L 95 22 L 85 62 L 32 62 L 35 70 L 84 70 L 84 78 L 29 78 L 13 18 L 3 18 Z
 M 30 88 A 8 8 cd2 cd Z
 M 68 88 A 8 8 cd2 cd Z
bag
 M 30 32 L 30 26 A 20 20 cd2 cd2 L 70 32 L 90 32 L 94 94 L 6 94 L 10 32 Z M 38 32 L 62 32 L 62 26 A 12 12 0 -cd2 Z
gift
 M 6 34 L 45 34 L 45 51 L 6 51 Z
 M 55 34 L 94 34 L 94 51 L 55 51 Z
 M 12 56 L 45 56 L 45 94 L 12 94 Z
 M 55 56 L 88 56 L 88 94 L 55 94 Z
 M 48 30 C 20 32 14 8 30 8 C 40 8 46 20 48 30 Z M 41 24 C 38 17 34 14 30 14 C 24 15 27 23 41 24 Z
 M 52 30 C 80 32 86 8 70 8 C 60 8 54 20 52 30 Z M 59 24 C 73 23 76 15 70 14 C 66 14 62 17 59 24 Z
bars
 M 8 58 L 27 58 L 27 92 L 8 92 Z
 M 33 40 L 52 40 L 52 92 L 33 92 Z
 M 58 24 L 77 24 L 77 92 L 58 92 Z
 M 82 8 L 95 8 L 95 92 L 82 92 Z
up
 M 4 78 L 34 48 L 52 64 L 77 34 L 65 23 L 96 14 L 92 47 L 83 39 L 53 76 L 35 60 L 12 86 Z
down
 M 4 22 L 34 52 L 52 36 L 77 66 L 65 77 L 96 86 L 92 53 L 83 61 L 53 24 L 35 40 L 12 14 Z
# time
calendar
 M 10 16 L 90 16 L 90 94 L 10 94 Z M 17 87 L 83 87 L 83 38 L 17 38 Z
 M 26 6 L 35 6 L 35 12 L 26 12 Z
 M 65 6 L 74 6 L 74 12 L 65 12 Z
 M 24 45 L 35 45 L 35 56 L 24 56 Z
 M 44.5 45 L 55.5 45 L 55.5 56 L 44.5 56 Z
 M 65 45 L 76 45 L 76 56 L 65 56 Z
 M 24 65 L 35 65 L 35 76 L 24 76 Z
 M 44.5 65 L 55.5 65 L 55.5 76 L 44.5 76 Z
 M 65 65 L 76 65 L 76 76 L 65 76 Z
clock
 M 5 50 A 45 45 cd2 cd Z M 14 50 A 36 36 cd2 -cd Z
 M 46 22 L 54 22 L 54 48 L 71 60 L 66 67 L 46 53 Z
hourglass
 M 16 5 L 84 5 L 84 14 L 16 14 Z
 M 16 86 L 84 86 L 84 95 L 16 95 Z
 M 22 17 L 78 17 C 78 36 64 44 56 50 C 64 56 78 64 78 83 L 22 83 C 22 64 36 56 44 50 C 36 44 22 36 22 17 Z M 32 78 L 68 78 C 66 70 58 64 50 60 C 42 64 34 70 32 78 Z
# signs
check
 M 5 53 L 18 39 L 39 60 L 83 13 L 96 26 L 40 87 Z
cross
 M 78.28 10.4 L 89.6 21.72 L 61.31 50 L 89.6 78.28 L 78.28 89.6 L 50 61.31 L 21.72 89.6 L 10.4 78.28 L 38.69 50 L 10.4 21.72 L 21.72 10.4 L 50 38.69 Z
plus
 M 40 6 L 60 6 L 60 40 L 94 40 L 94 60 L 60 60 L 60 94 L 40 94 L 40 60 L 6 60 L 6 40 L 40 40 Z
warning
 M 43 11 C 46 5 54 5 57 11 L 96 82 C 99 88 96 93 90 93 L 10 93 C 4 93 1 88 4 82 Z M 45 65 L 55 65 L 57 34 L 43 34 Z M 43.5 77 A 6.5 6.5 cd2 -cd Z
info
 M 5 50 A 45 45 cd2 cd Z M 43 27 A 7 7 cd2 -cd Z M 38 48 L 44 48 L 44 71 L 38 71 L 38 78 L 63 78 L 63 71 L 57 71 L 57 41 L 38 41 Z
question
 M 5 50 A 45 45 cd2 cd Z M 32 40 L 43 40 C 43 25 61 26 60 37 C 59 46 44 46 45 62 L 56 62 C 56 51 71 50 71 36 C 71 14 31 13 32 40 Z M 44 73 A 6.5 6.5 cd2 -cd Z
star
 M 50 5 L 61.76 36.82 L 95.65 38.17 L 69.02 59.18 L 78.21 91.83 L 50 73 L 21.79 91.83 L 30.98 59.18 L 4.35 38.17 L 38.24 36.82 Z
flag
 M 16 5 L 24 5 L 24 96 L 16 96 Z
 M 28 10 C 44 2 58 20 88 10 L 88 54 C 58 64 44 46 28 54 Z
pin
 M 50 97 C 40 76 17 58 17 36 A 33 33 cd2 cd2 C 83 58 60 76 50 97 Z M 37 36 A 13 13 cd2 -cd Z
thumb
 M 5 46 A 4 4 cd2 cd4 L 21 42 A 4 4 tcd4 cd4 L 25 88 A 4 4 0 cd4 L 9 92 A 4 4 cd4 cd4 Z
 M 31 45 C 40 38 46 28 47 12 C 48 2 65 4 64 20 C 64 27 62 33 60 38 L 86 38 C 96 38 98 50 90 54 C 96 58 94 68 87 69 C 91 74 88 82 81 82 C 83 88 79 92 73 92 L 46 92 C 40 92 36 89 31 87 Z
search
 M 6 40 A 34 34 cd2 cd Z M 15 40 A 25 25 cd2 -cd Z
 M 59 67 L 67 59 L 95 87 L 87 95 Z
bulb
 M 50 5 A 31 31 tcd4 cd4 C 81 50 66 56 65 70 L 35 70 C 34 56 19 50 19 36 A 31 31 cd2 cd4 Z
 M 35 78 A 4 4 cd2 cd4 L 61 74 A 4 4 tcd4 cd4 L 65 78 A 4 4 0 cd4 L 39 82 A 4 4 cd4 cd4 Z
 M 39 86 L 61 86 C 60 97 40 97 39 86 Z
# nature
car
 M 24 26 L 72 26 L 84 48 C 92 49 97 53 97 60 L 97 74 L 88 74 A 11 11 0 -cd2 L 36 74 A 11 11 0 -cd2 L 3 74 L 3 56 C 3 50 7 48 14 47 Z M 22 47 L 46 47 L 46 33 L 29 33 Z M 52 47 L 75 47 L 68 33 L 52 33 Z
 M 16.5 75 A 8.5 8.5 cd2 cd Z
 M 68.5 75 A 8.5 8.5 cd2 cd Z
bus
 M 14 12 L 86 12 A 8 8 tcd4 cd4 L 94 74 L 84 74 A 10 10 0 -cd2 L 36 74 A 10 10 0 -cd2 L 6 74 L 6 20 A 8 8 cd2 cd4 Z M 14 44 L 34 44 L 34 22 L 14 22 Z M 40 44 L 60 44 L 60 22 L 40 22 Z M 66 44 L 86 44 L 86 22 L 66 22 Z
 M 18 76 A 8 8 cd2 cd Z
 M 66 76 A 8 8 cd2 cd Z
bicycle
 M 3 64 A 20 20 cd2 cd Z M 9 64 A 14 14 cd2 -cd Z
 M 57 64 A 20 20 cd2 cd Z M 63 64 A 14 14 cd2 -cd Z
 M 20.32 62.66 L 35.32 32.66 L 40.68 35.34 L 25.68 65.34 Z
 M 38 33 L 66 33 L 66 39 L 38 39 Z
 M 24 61 L 50 61 L 50 67 L 24 67 Z
 M 47.43 62.46 L 65.43 32.46 L 70.57 35.54 L 52.57 65.54 Z
 M 74.17 64.99 L 60.17 24.99 L 65.83 23.01 L 79.83 63.01 Z
 M 45.16 65.97 L 33.16 30.97 L 38.84 29.03 L 50.84 64.03 Z
 M 56 20 L 72 20 L 72 26 L 56 26 Z
 M 28 26 L 44 26 L 44 32 L 28 32 Z
plane
 M 50 3 C 56 3 58 12 58 20 L 58 36 L 97 62 L 97 71 L 58 58 L 57 80 L 69 89 L 69 95 L 50 90 L 31 95 L 31 89 L 43 80 L 42 58 L 3 71 L 3 62 L 42 36 L 42 20 C 42 12 44 3 50 3 Z
sun
 M 29 50 A 21 21 cd2 cd Z
 M 45.5 4 L 54.5 4 L 54.5 21 L 45.5 21 Z
 M 79.34 14.29 L 85.71 20.66 L 73.69 32.68 L 67.32 26.31 Z
 M 96 45.5 L 96 54.5 L 79 54.5 L 79 45.5 Z
 M 85.71 79.34 L 79.34 85.71 L 67.32 73.69 L 73.69 67.32 Z
 M 54.5 96 L 45.5 96 L 45.5 79 L 54.5 79 Z
 M 20.66 85.71 L 14.29 79.34 L 26.31 67.32 L 32.68 73.69 Z
 M 4 54.5 L 4 45.5 L 21 45.5 L 21 54.5 Z
 M 14.29 20.66 L 20.66 14.29 L 32.68 26.31 L 26.31 32.68 Z
moon
 M 36.32 13.91 A 42 42 15484400 -14425312 A 37 37 3543665 9456158 Z
cloud
 M 26 82 A 21 21 cd4 9600000 C 24 26 38 16 52 18 C 64 20 72 28 74 38 C 88 38 97 48 97 60 C 97 73 88 82 75 82 Z
rain
 M 26 62 A 19 19 cd4 9600000 C 24 14 38 5 52 6 C 64 7 72 15 74 25 C 88 25 97 33 97 44 C 97 55 88 62 75 62 Z
 M 27 69 L 34 69 L 26 93 L 19 93 Z
 M 50 69 L 57 69 L 49 93 L 42 93 Z
 M 73 69 L 80 69 L 72 93 L 65 93 Z
snow
 M 46.5 3 L 53.5 3 L 53.5 97 L 46.5 97 Z
 M 88.95 23.47 L 92.45 29.53 L 11.05 76.53 L 7.55 70.47 Z
 M 92.45 70.47 L 88.95 76.53 L 7.55 29.53 L 11.05 23.47 Z
 M 50 25 L 35 13 L 39 8 L 50 16.5 L 61 8 L 65 13 Z
 M 71.65 37.5 L 74.54 18.51 L 80.87 19.47 L 79.01 33.25 L 91.87 38.53 L 89.54 44.49 Z
 M 71.65 62.5 L 89.54 55.51 L 91.87 61.47 L 79.01 66.75 L 80.87 80.53 L 74.54 81.49 Z
 M 50 75 L 65 87 L 61 92 L 50 83.5 L 39 92 L 35 87 Z
 M 28.35 62.5 L 25.46 81.49 L 19.13 80.53 L 20.99 66.75 L 8.13 61.47 L 10.46 55.51 Z
 M 28.35 37.5 L 10.46 44.49 L 8.13 38.53 L 20.99 33.25 L 19.13 19.47 L 25.46 18.51 Z
umbrella
 M 50 4 A 4 4 tcd4 cd4 L 54 14 C 78 16 94 32 96 54 C 90 46 78 46 72 54 C 68 47 60 45 54 48 L 54 80 A 16 16 0 cd2 L 30 80 L 22 80 L 22 78 L 30 78 L 30 80 A 8 8 cd2 -cd2 L 46 48 C 40 45 32 47 28 54 C 22 46 10 46 4 54 C 6 32 22 16 46 14 L 46 8 A 4 4 cd2 cd4 Z
tree
 M 50 3 L 76 34 L 64 34 L 84 58 L 68 58 L 92 82 L 8 82 L 32 58 L 16 58 L 36 34 L 24 34 Z
 M 43 82 L 57 82 L 57 97 L 43 97 Z
flower
 M 38.6 13 A 11.4 11.4 cd2 cd Z
 M 58.52 24.5 A 11.4 11.4 cd2 cd Z
 M 58.52 47.5 A 11.4 11.4 cd2 cd Z
 M 38.6 59 A 11.4 11.4 cd2 cd Z
 M 18.68 47.5 A 11.4 11.4 cd2 cd Z
 M 18.68 24.5 A 11.4 11.4 cd2 cd Z
 M 41 36 A 9 9 cd2 cd Z
 M 46 73 L 54 73 L 54 97 L 46 97 Z
 M 57 90 C 60 76 74 72 88 74 C 86 88 72 95 57 90 Z
 M 43 90 C 40 76 26 72 12 74 C 14 88 28 95 43 90 Z
paw
 M 25 68 A 25 21 cd2 cd Z
 M 8 44 A 10 13 cd2 cd Z
 M 28.5 23 A 10.5 15 cd2 cd Z
 M 52.5 23 A 10.5 15 cd2 cd Z
 M 73 44 A 10 13 cd2 cd Z
fish
 M 3 50 C 18 22 52 18 72 46 L 95 24 C 90 42 90 58 95 76 L 72 54 C 52 82 18 78 3 50 Z M 20 44 A 5 5 cd2 -cd Z
# health
cup
 M 10 34 L 74 34 L 74 42 L 80 42 A 15 15 tcd4 cd2 L 73 72 C 70 82 64 88 56 88 L 28 88 C 16 88 10 78 10 64 Z M 74 50 L 74 63 L 80 63 A 6.5 6.5 cd4 -cd2 Z
 M 28 8 C 20 16 36 18 28 28 L 34 28 C 42 18 26 16 34 8 Z
 M 48 8 C 40 16 56 18 48 28 L 54 28 C 62 18 46 16 54 8 Z
cutlery
 M 18 4 L 24 4 L 24 30 L 28 30 L 28 4 L 34 4 L 34 30 L 38 30 L 38 4 L 44 4 L 44 36 C 44 46 39 50 36 51 L 37 96 L 25 96 L 26 51 C 23 50 18 46 18 36 Z
 M 80 4 L 80 96 L 69 96 L 69 60 L 60 60 C 58 34 66 10 80 4 Z
apple
 M 50 30 C 40 22 14 22 12 48 C 11 72 28 96 40 95 C 46 95 47 92 50 92 C 53 92 54 95 60 95 C 72 96 89 72 88 48 C 86 22 60 22 50 30 Z
 M 52 25 C 50 12 60 3 74 4 C 74 17 64 26 52 25 Z
cake
 M 6 86 L 94 86 L 94 94 L 6 94 Z
 M 14 82 L 14 64 C 22 72 30 72 38 64 C 46 72 54 72 62 64 C 70 72 78 72 86 64 L 86 82 Z
 M 14 58 L 14 48 L 86 48 L 86 58 C 78 66 70 66 62 58 C 54 66 46 66 38 58 C 30 66 22 66 14 58 Z
 M 25 28 L 32 28 L 32 45 L 25 45 Z
 M 46.5 28 L 53.5 28 L 53.5 45 L 46.5 45 Z
 M 68 28 L 75 28 L 75 45 L 68 45 Z
 M 28.5 8 C 35.5 15 33.5 24 28.5 24 C 23.5 24 21.5 15 28.5 8 Z
 M 50 8 C 57 15 55 24 50 24 C 45 24 43 15 50 8 Z
 M 71.5 8 C 78.5 15 76.5 24 71.5 24 C 66.5 24 64.5 15 71.5 8 Z
medicine
 M 45 19 L 81 55 A 18.4 18.4 18900000 cd2 L 19 45 A 18.4 18.4 8100000 cd2 Z M 41.77 61.77 L 61.77 41.77 L 58.23 38.23 L 38.23 58.23 Z
health
 M 5 17 A 12 12 cd2 cd4 L 83 5 A 12 12 tcd4 cd4 L 95 83 A 12 12 0 cd4 L 17 95 A 12 12 cd4 cd4 Z M 41 41 L 20 41 L 20 59 L 41 59 L 41 80 L 59 80 L 59 59 L 80 59 L 80 41 L 59 41 L 59 20 L 41 20 Z
glasses
 M 4 56 A 21 21 cd2 cd Z M 11 56 A 14 14 cd2 -cd Z
 M 54 56 A 21 21 cd2 cd Z M 61 56 A 14 14 cd2 -cd Z
 M 43 50 C 46 45 54 45 57 50 L 57 58 C 54 53 46 53 43 58 Z
 M 4 56 L 16 26 L 28 24 L 29 31 L 21 33 L 11 56 Z
 M 96 56 L 84 26 L 72 24 L 71 31 L 79 33 L 89 56 Z
# work
book
 M 47 20 C 36 10 20 9 4 12 L 4 82 C 20 79 36 80 47 90 Z
 M 53 20 C 64 10 80 9 96 12 L 96 82 C 80 79 64 80 53 90 Z
pencil
 M 72 6 L 94 28 L 84 38 L 62 16 Z
 M 57 21 L 79 43 L 34 88 L 12 66 Z
 M 9 71 L 29 91 L 4 96 Z
note
 M 34 14 L 90 4 L 90 72 A 15 12 0 -cd C 90 62 86 58 80 58 L 80 28 L 44 35 L 44 82 A 15 12 0 -cd L 34 70 Z
trophy
 M 26 6 L 74 6 L 74 12 L 94 12 C 95 36 86 48 71 50 C 67 58 61 62 55 64 L 55 78 L 68 82 L 72 94 L 28 94 L 32 82 L 45 78 L 45 64 C 39 62 33 58 29 50 C 14 48 5 36 6 12 L 26 12 Z M 14 20 C 15 32 19 39 26 41 L 26 20 Z M 74 20 L 74 41 C 81 39 85 32 86 20 Z
gear
 M 42.13 15.9 L 43.05 3.52 L 56.95 3.52 L 57.87 15.9 L 68.55 20.32 L 77.96 12.22 L 87.78 22.04 L 79.68 31.45 L 84.1 42.13 L 96.48 43.05 L 96.48 56.95 L 84.1 57.87 L 79.68 68.55 L 87.78 77.96 L 77.96 87.78 L 68.55 79.68 L 57.87 84.1 L 56.95 96.48 L 43.05 96.48 L 42.13 84.1 L 31.45 79.68 L 22.04 87.78 L 12.22 77.96 L 20.32 68.55 L 15.9 57.87 L 3.52 56.95 L 3.52 43.05 L 15.9 42.13 L 20.32 31.45 L 12.22 22.04 L 22.04 12.22 L 31.45 20.32 Z M 35 50 A 15 15 cd2 -cd Z
wrench
 M 64 5 C 74 3 84 6 90 12 L 74 26 L 76 37 L 87 39 L 97 24 C 101 40 92 58 74 58 C 70 58 67 57 64 56 L 30 91 C 20 101 0 84 11 72 L 46 38 C 40 24 48 8 64 5 Z M 16 81 A 5 5 cd2 -cd Z
""";
}
