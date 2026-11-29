using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using GrimPlanner.Core.Export;

namespace GrimPlanner.Core.Army;

/// <summary>
/// An army list as plain text, as a PDF, or as a BattleScribe roster (.ros/.rosz). The roster carries
/// the data's ids (entry ids, "link::entry" for linked entries, the group of a wargear choice) so list
/// builders can match the units; GrimPlanner does not evaluate the data's rules, so another tool may
/// still find things to fix in it.
/// </summary>
public static class ListExport
{
    /// <summary>The lines of a list: header, total, every unit with its size, points and wargear.</summary>
    public static IReadOnlyList<PdfLine> Lines(ArmyList list, ArmyData? data, ListReport report, Func<ListWarning, string>? describe = null)
    {
        var lines = new List<PdfLine>
        {
            new($"{list.CatalogueName}{(string.IsNullOrEmpty(list.SystemName) ? string.Empty : " · " + list.SystemName)}"),
            new($"{report.Points} / {list.PointsLimit} pts", Bold: true, Size: 12f),
            new(string.Empty),
        };
        foreach (var unit in list.Units)
        {
            var sheet = data?.Find(unit.DatasheetId);
            var points = report.UnitPoints.TryGetValue(unit.Id, out var p) ? p.ToString(CultureInfo.InvariantCulture) : "?";
            var size = unit.Models > 1 ? $" ×{unit.Models}" : string.Empty;
            lines.Add(new PdfLine($"{unit.Name}{size}  [{points} pts]", Bold: true));
            if (sheet is not null)
            {
                foreach (var group in sheet.Wargear)
                {
                    if (unit.Wargear.TryGetValue(group.Id, out var chosen) && group.Options.FirstOrDefault(o => o.Id == chosen) is { } option)
                    {
                        var owner = group.Owner == sheet.Name ? string.Empty : group.Owner + ": ";
                        lines.Add(new PdfLine($"{owner}{option.Name}", Indent: 1));
                    }
                }
            }
            if (!string.IsNullOrWhiteSpace(unit.Notes))
            {
                lines.Add(new PdfLine(unit.Notes!, Indent: 1));
            }
        }
        if (describe is not null && report.Warnings.Count > 0)
        {
            lines.Add(new PdfLine(string.Empty));
            lines.AddRange(report.Warnings.Select(w => new PdfLine("! " + describe(w))));
        }
        return lines;
    }

    public static string Text(string title, IEnumerable<PdfLine> lines)
    {
        var text = new StringBuilder();
        text.AppendLine(title);
        foreach (var line in lines)
        {
            text.Append(' ', line.Indent * 2).AppendLine(line.Text);
        }
        return text.ToString();
    }

    public static byte[] Pdf(string title, IEnumerable<PdfLine> lines) => SimplePdf.Write(title, lines);

    private const string RosterNamespace = "http://www.battlescribe.net/schema/rosterSchema";

    /// <summary>The list as BattleScribe roster XML (.ros).</summary>
    public static string Roster(ArmyList list, ArmyData data, ListReport report)
    {
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false };
        var text = new StringBuilder();
        using (var writer = XmlWriter.Create(new StringWriterUtf8(text), settings))
        {
            writer.WriteStartDocument(standalone: true);
            writer.WriteStartElement("roster", RosterNamespace);
            writer.WriteAttributeString("id", Id(list.Id));
            writer.WriteAttributeString("name", list.Name);
            writer.WriteAttributeString("battleScribeVersion", "2.03");
            writer.WriteAttributeString("gameSystemId", data.SystemId);
            writer.WriteAttributeString("gameSystemName", data.SystemName);
            writer.WriteAttributeString("gameSystemRevision", data.SystemRevision.ToString(CultureInfo.InvariantCulture));
            Costs(writer, "costs", "cost", data, report.Points);
            Costs(writer, "costLimits", "costLimit", data, list.PointsLimit);
            writer.WriteStartElement("forces");
            writer.WriteStartElement("force");
            writer.WriteAttributeString("id", Id(Guid.NewGuid()));
            writer.WriteAttributeString("name", data.ForceName);
            writer.WriteAttributeString("entryId", data.ForceEntryId);
            writer.WriteAttributeString("catalogueId", data.CatalogueId);
            writer.WriteAttributeString("catalogueRevision", data.CatalogueRevision.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("catalogueName", data.CatalogueName);
            writer.WriteStartElement("selections");
            foreach (var unit in list.Units)
            {
                if (data.Find(unit.DatasheetId) is not { } sheet)
                {
                    continue; // a unit the data no longer has can't be matched by another tool
                }
                writer.WriteStartElement("selection");
                writer.WriteAttributeString("id", Id(unit.Id));
                writer.WriteAttributeString("name", sheet.Name);
                writer.WriteAttributeString("entryId", sheet.LinkId == sheet.Id ? sheet.Id : $"{sheet.LinkId}::{sheet.Id}");
                writer.WriteAttributeString("number", "1");
                writer.WriteAttributeString("type", sheet.Kind);
                writer.WriteStartElement("selections");
                if (sheet.Kind == "unit")
                {
                    // models: the minimum of every line, the rest on the most numerous one
                    var spare = unit.Models - sheet.Models.Sum(m => m.Min);
                    var flexible = sheet.Models.OrderByDescending(m => m.Max - m.Min).FirstOrDefault();
                    foreach (var model in sheet.Models)
                    {
                        var count = model.Min + (model == flexible ? Math.Max(spare, 0) : 0);
                        if (count > 0 && !string.IsNullOrEmpty(model.EntryPath))
                        {
                            Selection(writer, model.Name, model.EntryPath, null, count, "model");
                        }
                    }
                }
                foreach (var group in sheet.Wargear)
                {
                    if (unit.Wargear.TryGetValue(group.Id, out var chosen) && group.Options.FirstOrDefault(o => o.Id == chosen) is { } option)
                    {
                        Selection(writer, option.Name, string.IsNullOrEmpty(option.EntryPath) ? option.Id : option.EntryPath,
                            string.IsNullOrEmpty(group.GroupPath) ? null : group.GroupPath, 1, "upgrade", option.Points, data);
                    }
                }
                writer.WriteEndElement(); // selections
                // costs are per selection: the unit's own, the wargear's on its selections
                Costs(writer, "costs", "cost", data, sheet.PointsFor(unit.Models));
                writer.WriteEndElement(); // selection
            }
            writer.WriteEndElement(); // selections
            writer.WriteEndElement(); // force
            writer.WriteEndElement(); // forces
            writer.WriteEndElement(); // roster
            writer.WriteEndDocument();
        }
        return text.ToString();
    }

    /// <summary>A zipped roster (.rosz), the form BattleScribe and New Recruit share.</summary>
    public static byte[] Rosz(ArmyList list, ArmyData data, ListReport report)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry(SafeFileName(list.Name) + ".ros");
            using var stream = entry.Open();
            var bytes = new UTF8Encoding(false).GetBytes(Roster(list, data, report));
            stream.Write(bytes);
        }
        return output.ToArray();
    }

    public static string SafeFileName(string name)
    {
        var clean = new string((name ?? string.Empty).Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' or ':' ? '_' : c).ToArray()).Trim().Trim('.');
        clean = clean.Length > 80 ? clean[..80].TrimEnd(' ', '.') : clean;
        return string.IsNullOrEmpty(clean) ? "army" : clean;
    }

    private static void Selection(XmlWriter writer, string name, string entryId, string? entryGroupId, int number, string type, int points = 0, ArmyData? data = null)
    {
        writer.WriteStartElement("selection");
        writer.WriteAttributeString("id", Id(Guid.NewGuid()));
        writer.WriteAttributeString("name", name);
        writer.WriteAttributeString("entryId", entryId);
        if (entryGroupId is not null)
        {
            writer.WriteAttributeString("entryGroupId", entryGroupId);
        }
        writer.WriteAttributeString("number", number.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("type", type);
        if (data is not null && points != 0)
        {
            Costs(writer, "costs", "cost", data, points);
        }
        writer.WriteEndElement();
    }

    private static void Costs(XmlWriter writer, string list, string item, ArmyData data, int points)
    {
        writer.WriteStartElement(list);
        writer.WriteStartElement(item);
        writer.WriteAttributeString("name", "pts");
        writer.WriteAttributeString("typeId", data.PointsTypeId);
        writer.WriteAttributeString("value", points.ToString("0.0", CultureInfo.InvariantCulture));
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    /// <summary>BattleScribe ids look like "1a2b-3c4d-5e6f-7a8b".</summary>
    private static string Id(Guid guid)
    {
        var hex = guid.ToString("N");
        return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
    }

    private sealed class StringWriterUtf8 : StringWriter
    {
        public StringWriterUtf8(StringBuilder builder) : base(builder, CultureInfo.InvariantCulture)
        {
        }

        public override Encoding Encoding => new UTF8Encoding(false);
    }
}
