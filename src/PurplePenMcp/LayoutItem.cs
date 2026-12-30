using System.ComponentModel;

namespace PurplePen.Mcp
{
    /// <summary>
    /// Something to add to the printed page around the map. All sizes are mm on paper.
    /// </summary>
    public sealed record LayoutItem(
        [property: Description("text, image, table, rectangle, line, or white (a white area that hides the map).")] string Type,
        [property: Description("Left side, in mm from the left edge of the paper. For a line, where it starts.")] double X,
        [property: Description("Top side, in mm from the top edge of the paper. For a line, where it starts.")] double Y,
        [property: Description("Width in mm. Text: the space for align, optional when aligned left. Image: optional if height is given; with both, the image is centered in that box and never distorted. Table: optional if columnWidths are given or the columns should fit their text. Line: how far it goes to the right.")] double? Width = null,
        [property: Description("Height in mm. Not used for text and tables. Line: how far it goes down.")] double? Height = null,
        [property: Description("Text; use \\n for more lines. Purple Pen replaces $(CourseName), $(EventTitle), $(PrintScale), $(CourseLength), $(CourseClimb) and $(ClassList) for each course.")] string? Text = null,
        [property: Description("Rows of a table, each an array with the text of its cells.")] string[][]? Rows = null,
        [property: Description("Widths of the table's columns in mm.")] double[]? ColumnWidths = null,
        [property: Description("Show the first row of a table in bold.")] bool HeaderRow = false,
        [property: Description("Full path of an image: PNG, JPEG, GIF, BMP or TIFF.")] string? File = null,
        [property: Description("Font name, for text and tables.")] string Font = "Roboto",
        [property: Description("Font size in points, for text and tables.")] double SizePt = 10,
        bool Bold = false,
        bool Italic = false,
        [property: Description("left, center or right, for text.")] string Align = "left",
        [property: Description("black, purple, or CMYK as four numbers from 0 to 1, such as 0,1,1,0 for red.")] string Color = "black",
        [property: Description("Width of lines and borders in mm. 0 for a table without lines.")] double LineWidth = 0.2,
        [property: Description("Put white under a text or table, so the map doesn't show through.")] bool White = false);
}
