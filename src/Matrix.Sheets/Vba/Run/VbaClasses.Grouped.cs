// SPDX-FileCopyrightText: 2026 Mátrix contributors
// SPDX-License-Identifier: GPL-3.0-or-later
using Matrix.Sheets.Editing;
using Matrix.Sheets.Files;
using Matrix.Sheets.Model;
using Matrix.Sheets.Shapes;

namespace Matrix.Sheets.Vba.Run;

/// <summary>Groups and tied lines, as macros see them. Diagrams of words Excel has made ("SmartArt") can only be told from the rest.</summary>
internal static partial class VbaClasses
{
    private static IEnumerable<VbaMember> OfGroups() =>
    [
        Get("Child", (r, o) => Tri(r.InsideOf(D(o)) is not null), VbaType.Long),
        Get("ParentGroup", (r, o) => r.GroupOf(D(o)), gives: "Shape"),
        Get("GroupItems", (r, o) => r.ItemsOf(D(o)), gives: "GroupShapes"),
        Call("Ungroup", (r, o, _) => r.Ungroup(D(o)), gives: "ShapeRange"),
        Get("Connector", (r, o) => Tri(r.IsConnector(D(o))), VbaType.Long),
        Get("ConnectorFormat", (r, o) => r.IsConnector(D(o)) ? new VbaPart(ConnectorFormat!, D(o)) : throw new VbaError(VbaRunner.NoDrawing), gives: "ConnectorFormat"),
        Do("RerouteConnections", (r, o, _) => r.Reroute(D(o))),
        Get("HasSmartArt", (r, o) => Tri(r.IsSmartArt(D(o))), VbaType.Long),
    ];

    public static readonly VbaClass GroupShapes = new VbaClass("GroupShapes").With(
        Get("Count", (_, o) => ((VbaDrawnList)o).All.Count, VbaType.Long),
        Call("Item Index", (r, o, a) =>
        {
            var all = ((VbaDrawnList)o).All;
            var index = r.Plain(a[0]);
            return (index is string name ? all.FirstOrDefault(d => r.NameOf(d).Equals(name, StringComparison.OrdinalIgnoreCase)) : r.Int(index) is >= 1 and var n && n <= all.Count ? all[n - 1] : null) ?? throw new VbaError(1004);
        }, gives: "Shape"));

    private static readonly string[] LineKinds = ["straightConnector1", "bentConnector3", "curvedConnector3"];

    public static readonly VbaClass ConnectorFormat = new VbaClass("ConnectorFormat").With(
        OfDrawn("Type", (r, d) => LineRoute.FamilyOf(r.Line(d).Preset) switch { "bent" => 2, "curved" => 3, _ => 1 }, (r, d, v) =>
        {
            _ = r.Line(d);
            r.Editor.SetShapeKind(d.Sheet, d.Now, r.Convert.ToInt(v) is >= 1 and <= 3 and var kind ? LineKinds[kind - 1] : throw new VbaError(VbaRunner.NoDrawing));
            r.Touch(d.Sheet, Area.Of(0, 0));
        }, VbaType.Long),
        Do("BeginConnect ConnectedShape ConnectionSite", (r, o, a) => r.Tie(D(o), r.EndAt(D(o), a[0], a[1]), null)),
        Do("EndConnect ConnectedShape ConnectionSite", (r, o, a) => r.Tie(D(o), null, r.EndAt(D(o), a[0], a[1]))),
        Do("BeginDisconnect", (r, o, _) => r.Tie(D(o), LineEnd.Loose(0, 0), null)),
        Do("EndDisconnect", (r, o, _) => r.Tie(D(o), null, LineEnd.Loose(0, 0))),
        Get("BeginConnected", (r, o) => Tri(r.TieOf(D(o), false) is not null), VbaType.Long),
        Get("EndConnected", (r, o) => Tri(r.TieOf(D(o), true) is not null), VbaType.Long),
        Get("BeginConnectedShape", (r, o) => r.TieOf(D(o), false)?.Shape ?? throw new VbaError(1004), gives: "Shape"),
        Get("EndConnectedShape", (r, o) => r.TieOf(D(o), true)?.Shape ?? throw new VbaError(1004), gives: "Shape"),
        Get("BeginConnectionSite", (r, o) => r.TieOf(D(o), false)?.Site ?? 0, VbaType.Long),
        Get("EndConnectionSite", (r, o) => r.TieOf(D(o), true)?.Site ?? 0, VbaType.Long));
}
