# Purple Pen MCP server

Lets an AI assistant work with Purple Pen events: cut circles and lines so they don't hide map details, set the
paper and print areas of many courses at once, render courses, run the event audit and export PDFs.

It runs on your computer without a window and talks to the assistant over standard input and output. The opened event
is never changed; changes are saved to a new `.ppen` file. Images and event data that the assistant asks for are sent
to the provider of the AI model, so think about that before using it for a race that is still secret.

## Install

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
thumb based on ISOM 2017 and ISSprOM 2019 symbol numbers: point features, short cliffs and line features that a leg
runs along are cut, contours and vegetation boundaries are not, and at most 100° of a circle or 20 % of a leg is cut.
Check the result with `render` before printing. Hidden details can't be found on PDF and bitmap maps.
