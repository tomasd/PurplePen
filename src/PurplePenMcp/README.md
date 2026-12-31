# Purple Pen MCP server

Lets an AI assistant work with Purple Pen events: cut circles so they don't hide map details, set the paper and print
areas of many courses at once, add or copy a page layout, render courses, run the event audit and export PDFs.

It runs on your computer without a window and talks to the assistant over standard input and output. The opened event
is never changed; changes are saved to a new `.ppen` file. Images and event data that the assistant asks for are sent
to the provider of the AI model, so think about that before using it for a race that is still secret.

## Install

The simplest way is a package for the Claude app: download the `.mcpb` file for your computer from
[Releases](https://github.com/tomasd/PurplePen/releases), open it with Claude and confirm. It contains everything it needs.

- `mac-apple-silicon`: Mac with an Apple chip (M1 or later), macOS 13 or later
- `mac-intel`: Mac with an Intel processor, macOS 13 or later
- `windows`: Windows

To make the package yourself, run `python PurplePenMcp/Bundle/build.py osx-arm64 bundle` in the `src` directory.

### From source

Build it with the .NET 10 SDK, in the `src` directory:

    dotnet build PurplePenMcp/PurplePenMcp.csproj -c Release

Claude Code:

    claude mcp add --scope user purple-pen -- dotnet /full/path/to/src/PurplePenMcp/bin/Release/net10.0/PurplePenMcp.dll

Claude Desktop (Settings > Developer > Edit Config), using the full path of `dotnet` because the app may not find it:

    {
      "mcpServers": {
        "purple-pen": {
          "command": "/full/path/to/dotnet",
          "args": ["/full/path/to/src/PurplePenMcp/bin/Release/net10.0/PurplePenMcp.dll"]
        }
      }
    }

## Which cuts are recommended

`find_hidden_details` computes what the circles and lines cover from the map file. Its recommendations are rules of
thumb based on ISOM 2017 and ISSprOM 2019 symbol numbers. Lines between controls are only checked when you ask for it,
because the map usually shows through the purple. Point features, short cliffs and line features that a leg
runs along are cut, contours and vegetation boundaries are not, and at most 100° of a circle or 20 % of a leg is cut.
Check the result with `render` before printing. Hidden details can't be found on PDF and bitmap maps.

## Page layout

`add_layout` puts titles, logos, tables, control descriptions, lines and white areas on the page, in mm on paper. `copy_layout` takes them
from another event or from an OCAD or OpenMapper map, and can replace texts on the way, such as the name of the map.
They become ordinary special objects of Purple Pen, so you can edit them there.

- Set the paper and print area first; the objects don't move with it.
- Logos, legends and rotated texts of a map become images. Its white areas are copied only on request.
- Fonts that aren't installed are replaced by Roboto.
- A layout that exists only in a PDF or picture can be viewed with `view_map` and made again with `add_layout`.

## Cropping a map

`crop_map` cuts a rectangle out of an OCAD or OpenMapper map and saves it as a new map file of the same version.
Coordinates, scale and georeferencing don't change, so courses made on the whole map still fit.

- Lines and areas are cut exactly at the edge. Dashed lines get new dashes from the cut, so the gaps can move.
- Point symbols and texts stay whole if their middle is inside, and images if any part is. Rectangles that reach over the edge,
  such as a frame around the whole map, are removed.
- Templates of the map are not cropped.
