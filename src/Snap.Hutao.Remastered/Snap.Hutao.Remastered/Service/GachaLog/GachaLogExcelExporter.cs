// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.ExceptionService;
using Snap.Hutao.Remastered.Model.Entity;
using Snap.Hutao.Remastered.Model.Intrinsic;
using Snap.Hutao.Remastered.Model.Metadata.Abstraction;
using Snap.Hutao.Remastered.Web.Hoyolab.Hk4e.Event.GachaInfo;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Snap.Hutao.Remastered.Service.GachaLog;

/// <summary>
/// Writes a local-only Excel workbook for a single wish-history archive.
/// The workbook uses the seven-column layout and pity calculation familiar to Genshin Wish Export.
/// </summary>
public static class GachaLogExcelExporter
{
    private const string SpreadsheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string OfficeRelationshipNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationshipNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string ContentTypeNamespace = "http://schemas.openxmlformats.org/package/2006/content-types";

    private static readonly SheetDefinition[] SheetDefinitions =
    [
        new(GachaType.ActivityAvatar, "角色活动祈愿"),
        new(GachaType.ActivityWeapon, "武器活动祈愿"),
        new(GachaType.ActivityCity, "集录祈愿"),
        new(GachaType.Standard, "常驻祈愿"),
        new(GachaType.NewBie, "新手祈愿"),
    ];

    public static byte[] CreateWorkbook(
        string uid,
        IEnumerable<GachaItem> sourceItems,
        GachaLogServiceMetadataContext metadataContext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uid);
        ArgumentNullException.ThrowIfNull(sourceItems);
        ArgumentNullException.ThrowIfNull(metadataContext);

        GachaItem[] items = sourceItems.ToArray();
        using MemoryStream output = new();

        using (ZipArchive workbook = new(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteContentTypes(workbook);
            WriteRootRelationships(workbook);
            WriteWorkbook(workbook);
            WriteWorkbookRelationships(workbook);
            WriteStyles(workbook);

            for (int index = 0; index < SheetDefinitions.Length; index++)
            {
                SheetDefinition definition = SheetDefinitions[index];
                GachaItem[] sheetItems = items
                    .Where(item => GetSheetType(item.GachaType) == definition.Type)
                    .OrderBy(item => item.Time)
                    .ThenBy(item => item.Id)
                    .ToArray();

                WriteWorksheet(workbook, index + 1, definition, sheetItems, metadataContext);
            }
        }

        return output.ToArray();
    }

    private static GachaType GetSheetType(GachaType type)
    {
        // The special 400 pool is the second half of the 301 event pool in GWE exports.
        return type is GachaType.SpecialActivityAvatar ? GachaType.ActivityAvatar : type;
    }

    private static void WriteContentTypes(ZipArchive archive)
    {
        WriteEntry(archive, "[Content_Types].xml", writer =>
        {
            writer.WriteStartElement("Types", ContentTypeNamespace);
            writer.WriteAttributeString("xmlns", ContentTypeNamespace);
            WriteDefaultContentType(writer, "rels", "application/vnd.openxmlformats-package.relationships+xml");
            WriteDefaultContentType(writer, "xml", "application/xml");
            WriteOverride(writer, "/xl/workbook.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
            WriteOverride(writer, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");

            for (int index = 1; index <= SheetDefinitions.Length; index++)
            {
                WriteOverride(writer, $"/xl/worksheets/sheet{index}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
            }

            writer.WriteEndElement();
        });
    }

    private static void WriteDefaultContentType(XmlWriter writer, string extension, string contentType)
    {
        writer.WriteStartElement("Default");
        writer.WriteAttributeString("Extension", extension);
        writer.WriteAttributeString("ContentType", contentType);
        writer.WriteEndElement();
    }

    private static void WriteOverride(XmlWriter writer, string partName, string contentType)
    {
        writer.WriteStartElement("Override");
        writer.WriteAttributeString("PartName", partName);
        writer.WriteAttributeString("ContentType", contentType);
        writer.WriteEndElement();
    }

    private static void WriteRootRelationships(ZipArchive archive)
    {
        WriteEntry(archive, "_rels/.rels", writer =>
        {
            writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
            writer.WriteAttributeString("xmlns", PackageRelationshipNamespace);
            writer.WriteStartElement("Relationship");
            writer.WriteAttributeString("Id", "rId1");
            writer.WriteAttributeString("Type", $"{OfficeRelationshipNamespace}/officeDocument");
            writer.WriteAttributeString("Target", "xl/workbook.xml");
            writer.WriteEndElement();
            writer.WriteEndElement();
        });
    }

    private static void WriteWorkbook(ZipArchive archive)
    {
        WriteEntry(archive, "xl/workbook.xml", writer =>
        {
            writer.WriteStartElement("workbook", SpreadsheetNamespace);
            writer.WriteAttributeString("xmlns", SpreadsheetNamespace);
            writer.WriteAttributeString("xmlns", "r", null, OfficeRelationshipNamespace);

            writer.WriteStartElement("bookViews", SpreadsheetNamespace);
            writer.WriteStartElement("workbookView", SpreadsheetNamespace);
            writer.WriteAttributeString("xWindow", "0");
            writer.WriteAttributeString("yWindow", "0");
            writer.WriteAttributeString("windowWidth", "24000");
            writer.WriteAttributeString("windowHeight", "12000");
            writer.WriteEndElement();
            writer.WriteEndElement();

            writer.WriteStartElement("sheets", SpreadsheetNamespace);
            for (int index = 0; index < SheetDefinitions.Length; index++)
            {
                writer.WriteStartElement("sheet", SpreadsheetNamespace);
                writer.WriteAttributeString("name", SheetDefinitions[index].Name);
                writer.WriteAttributeString("sheetId", (index + 1).ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("r", "id", OfficeRelationshipNamespace, $"rId{index + 1}");
                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndElement();
        });
    }

    private static void WriteWorkbookRelationships(ZipArchive archive)
    {
        WriteEntry(archive, "xl/_rels/workbook.xml.rels", writer =>
        {
            writer.WriteStartElement("Relationships", PackageRelationshipNamespace);
            writer.WriteAttributeString("xmlns", PackageRelationshipNamespace);

            for (int index = 1; index <= SheetDefinitions.Length; index++)
            {
                writer.WriteStartElement("Relationship");
                writer.WriteAttributeString("Id", $"rId{index}");
                writer.WriteAttributeString("Type", $"{OfficeRelationshipNamespace}/worksheet");
                writer.WriteAttributeString("Target", $"worksheets/sheet{index}.xml");
                writer.WriteEndElement();
            }

            writer.WriteStartElement("Relationship");
            writer.WriteAttributeString("Id", $"rId{SheetDefinitions.Length + 1}");
            writer.WriteAttributeString("Type", $"{OfficeRelationshipNamespace}/styles");
            writer.WriteAttributeString("Target", "styles.xml");
            writer.WriteEndElement();
            writer.WriteEndElement();
        });
    }

    private static void WriteStyles(ZipArchive archive)
    {
        WriteEntry(archive, "xl/styles.xml", writer =>
        {
            writer.WriteStartElement("styleSheet", SpreadsheetNamespace);
            writer.WriteAttributeString("xmlns", SpreadsheetNamespace);

            writer.WriteStartElement("fonts", SpreadsheetNamespace);
            writer.WriteAttributeString("count", "2");
            WriteFont(writer, bold: false);
            WriteFont(writer, bold: true);
            writer.WriteEndElement();

            writer.WriteStartElement("fills", SpreadsheetNamespace);
            writer.WriteAttributeString("count", "3");
            WriteFill(writer, "none");
            WriteFill(writer, "gray125");
            WriteSolidFill(writer, "FFE6E6E6");
            writer.WriteEndElement();

            writer.WriteStartElement("borders", SpreadsheetNamespace);
            writer.WriteAttributeString("count", "1");
            writer.WriteStartElement("border", SpreadsheetNamespace);
            writer.WriteElementString("left", SpreadsheetNamespace, string.Empty);
            writer.WriteElementString("right", SpreadsheetNamespace, string.Empty);
            writer.WriteElementString("top", SpreadsheetNamespace, string.Empty);
            writer.WriteElementString("bottom", SpreadsheetNamespace, string.Empty);
            writer.WriteElementString("diagonal", SpreadsheetNamespace, string.Empty);
            writer.WriteEndElement();
            writer.WriteEndElement();

            writer.WriteStartElement("cellStyleXfs", SpreadsheetNamespace);
            writer.WriteAttributeString("count", "1");
            WriteFormat(writer, fontId: 0, fillId: 0);
            writer.WriteEndElement();

            writer.WriteStartElement("cellXfs", SpreadsheetNamespace);
            writer.WriteAttributeString("count", "2");
            WriteFormat(writer, fontId: 0, fillId: 0);
            WriteFormat(writer, fontId: 1, fillId: 2, applyFont: true, applyFill: true);
            writer.WriteEndElement();

            writer.WriteStartElement("cellStyles", SpreadsheetNamespace);
            writer.WriteAttributeString("count", "1");
            writer.WriteStartElement("cellStyle", SpreadsheetNamespace);
            writer.WriteAttributeString("name", "Normal");
            writer.WriteAttributeString("xfId", "0");
            writer.WriteAttributeString("builtinId", "0");
            writer.WriteEndElement();
            writer.WriteEndElement();

            writer.WriteEndElement();
        });
    }

    private static void WriteFont(XmlWriter writer, bool bold)
    {
        writer.WriteStartElement("font", SpreadsheetNamespace);
        if (bold)
        {
            writer.WriteElementString("b", SpreadsheetNamespace, string.Empty);
        }

        writer.WriteStartElement("sz", SpreadsheetNamespace);
        writer.WriteAttributeString("val", "11");
        writer.WriteEndElement();
        writer.WriteStartElement("name", SpreadsheetNamespace);
        writer.WriteAttributeString("val", "Microsoft YaHei");
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteFill(XmlWriter writer, string pattern)
    {
        writer.WriteStartElement("fill", SpreadsheetNamespace);
        writer.WriteStartElement("patternFill", SpreadsheetNamespace);
        writer.WriteAttributeString("patternType", pattern);
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteSolidFill(XmlWriter writer, string color)
    {
        writer.WriteStartElement("fill", SpreadsheetNamespace);
        writer.WriteStartElement("patternFill", SpreadsheetNamespace);
        writer.WriteAttributeString("patternType", "solid");
        writer.WriteStartElement("fgColor", SpreadsheetNamespace);
        writer.WriteAttributeString("rgb", color);
        writer.WriteEndElement();
        writer.WriteStartElement("bgColor", SpreadsheetNamespace);
        writer.WriteAttributeString("indexed", "64");
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteFormat(XmlWriter writer, int fontId, int fillId, bool applyFont = false, bool applyFill = false)
    {
        writer.WriteStartElement("xf", SpreadsheetNamespace);
        writer.WriteAttributeString("numFmtId", "0");
        writer.WriteAttributeString("fontId", fontId.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("fillId", fillId.ToString(CultureInfo.InvariantCulture));
        writer.WriteAttributeString("borderId", "0");
        writer.WriteAttributeString("xfId", "0");
        if (applyFont)
        {
            writer.WriteAttributeString("applyFont", "1");
        }

        if (applyFill)
        {
            writer.WriteAttributeString("applyFill", "1");
        }

        writer.WriteEndElement();
    }

    private static void WriteWorksheet(
        ZipArchive archive,
        int sheetNumber,
        SheetDefinition definition,
        GachaItem[] items,
        GachaLogServiceMetadataContext metadataContext)
    {
        WriteEntry(archive, $"xl/worksheets/sheet{sheetNumber}.xml", writer =>
        {
            int lastRow = items.Length + 1;
            string lastCell = $"G{lastRow}";

            writer.WriteStartElement("worksheet", SpreadsheetNamespace);
            writer.WriteAttributeString("xmlns", SpreadsheetNamespace);

            writer.WriteStartElement("dimension", SpreadsheetNamespace);
            writer.WriteAttributeString("ref", $"A1:{lastCell}");
            writer.WriteEndElement();

            writer.WriteStartElement("sheetViews", SpreadsheetNamespace);
            writer.WriteStartElement("sheetView", SpreadsheetNamespace);
            writer.WriteAttributeString("workbookViewId", "0");
            writer.WriteStartElement("pane", SpreadsheetNamespace);
            writer.WriteAttributeString("ySplit", "1");
            writer.WriteAttributeString("topLeftCell", "A2");
            writer.WriteAttributeString("activePane", "bottomLeft");
            writer.WriteAttributeString("state", "frozen");
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteEndElement();

            writer.WriteStartElement("sheetFormatPr", SpreadsheetNamespace);
            writer.WriteAttributeString("defaultRowHeight", "18");
            writer.WriteEndElement();

            WriteColumns(writer);

            writer.WriteStartElement("sheetData", SpreadsheetNamespace);
            writer.WriteStartElement("row", SpreadsheetNamespace);
            writer.WriteAttributeString("r", "1");
            string[] headers = ["时间", "名称", "类型", "星级", "累计", "保底", "备注"];
            for (int column = 0; column < headers.Length; column++)
            {
                WriteTextCell(writer, $"{ColumnName(column + 1)}1", headers[column], style: 1);
            }

            writer.WriteEndElement();

            int total = 0;
            int pity = 0;
            for (int index = 0; index < items.Length; index++)
            {
                GachaItem item = items[index];
                total++;
                pity++;

                string name = item.ItemId.ToString(CultureInfo.InvariantCulture);
                int rank = 0;
                try
                {
                    INameQualityAccess metadata = metadataContext.GetNameQualityByItemId(item.ItemId);
                    name = metadata.Name;
                    rank = metadata.Quality is QualityType.QUALITY_ORANGE_SP ? 5 : (int)metadata.Quality;
                }
                catch (Exception exception) when (exception is HutaoException or KeyNotFoundException)
                {
                    // Preserve the record even if the current metadata snapshot does not know the item yet.
                }

                string type = item.ItemId.ToString(CultureInfo.InvariantCulture).Length == 8 ? "角色" : "武器";
                string remark = item.GachaType is GachaType.SpecialActivityAvatar ? "wish2" : string.Empty;

                writer.WriteStartElement("row", SpreadsheetNamespace);
                writer.WriteAttributeString("r", (index + 2).ToString(CultureInfo.InvariantCulture));

                WriteTextCell(writer, $"A{index + 2}", item.Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                WriteTextCell(writer, $"B{index + 2}", name);
                WriteTextCell(writer, $"C{index + 2}", type);
                WriteNumberCell(writer, $"D{index + 2}", rank);
                WriteNumberCell(writer, $"E{index + 2}", total);
                WriteNumberCell(writer, $"F{index + 2}", pity);
                WriteTextCell(writer, $"G{index + 2}", remark);
                writer.WriteEndElement();

                // The five-star record is included in the current pity value, then resets the counter.
                if (rank == 5)
                {
                    pity = 0;
                }
            }

            writer.WriteEndElement();

            writer.WriteStartElement("autoFilter", SpreadsheetNamespace);
            writer.WriteAttributeString("ref", $"A1:{lastCell}");
            writer.WriteEndElement();

            writer.WriteStartElement("pageMargins", SpreadsheetNamespace);
            writer.WriteAttributeString("left", "0.25");
            writer.WriteAttributeString("right", "0.25");
            writer.WriteAttributeString("top", "0.5");
            writer.WriteAttributeString("bottom", "0.5");
            writer.WriteAttributeString("header", "0.2");
            writer.WriteAttributeString("footer", "0.2");
            writer.WriteEndElement();

            writer.WriteEndElement();
        });
    }

    private static void WriteColumns(XmlWriter writer)
    {
        double[] widths = [20, 24, 10, 8, 10, 10, 12];
        writer.WriteStartElement("cols", SpreadsheetNamespace);
        for (int index = 0; index < widths.Length; index++)
        {
            writer.WriteStartElement("col", SpreadsheetNamespace);
            writer.WriteAttributeString("min", (index + 1).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("max", (index + 1).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("width", widths[index].ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("customWidth", "1");
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }

    private static void WriteTextCell(XmlWriter writer, string reference, string value, int style = 0)
    {
        writer.WriteStartElement("c", SpreadsheetNamespace);
        writer.WriteAttributeString("r", reference);
        writer.WriteAttributeString("t", "inlineStr");
        if (style > 0)
        {
            writer.WriteAttributeString("s", style.ToString(CultureInfo.InvariantCulture));
        }

        writer.WriteStartElement("is", SpreadsheetNamespace);
        writer.WriteStartElement("t", SpreadsheetNamespace);
        writer.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
        writer.WriteString(value);
        writer.WriteEndElement();
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteNumberCell(XmlWriter writer, string reference, int value)
    {
        writer.WriteStartElement("c", SpreadsheetNamespace);
        writer.WriteAttributeString("r", reference);
        writer.WriteStartElement("v", SpreadsheetNamespace);
        writer.WriteString(value.ToString(CultureInfo.InvariantCulture));
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static string ColumnName(int index)
    {
        return index switch
        {
            1 => "A",
            2 => "B",
            3 => "C",
            4 => "D",
            5 => "E",
            6 => "F",
            7 => "G",
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };
    }

    private static void WriteEntry(ZipArchive archive, string path, Action<XmlWriter> write)
    {
        ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using Stream stream = entry.Open();
        using XmlWriter writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false,
        });

        writer.WriteStartDocument();
        write(writer);
        writer.WriteEndDocument();
    }

    private sealed record SheetDefinition(GachaType Type, string Name);
}
