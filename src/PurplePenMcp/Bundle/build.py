"""Builds purple-pen-<runtime>.mcpb, a package that Claude Desktop installs with one click, and tries it out if it can run on this computer.

Usage: python build.py <runtime> <output directory>
The runtime is osx-arm64, osx-x64 or win-x64. Needs the .NET 10 SDK and Node.js.
"""
import glob
import json
import os
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.join(HERE, "..", "PurplePenMcp.csproj")
TEST_FILES = os.path.join(HERE, "..", "..", "TestFiles")
PLATFORMS = {"osx": "darwin", "win": "win32", "linux": "linux"}


def mcpb(*arguments):
    """Runs the packaging tool, which also validates the manifest."""
    npx = shutil.which("npx")
    subprocess.run([npx, "--yes", "@anthropic-ai/mcpb@2.1.2", *arguments], check=True)


def build(runtime, output):
    """Publishes the server with its own copy of .NET and packs it. Returns the package's file name."""
    with tempfile.TemporaryDirectory() as folder:
        subprocess.run(["dotnet", "publish", PROJECT, "-c", "Release", "-r", runtime, "--self-contained", "-p:DebugType=none",
                        "-o", os.path.join(folder, "server")], check=True)
        # Debugging information of libraries, which is most of the size on Windows.
        for symbols in glob.glob(os.path.join(folder, "server", "*.pdb")):
            os.remove(symbols)
        with open(os.path.join(HERE, "manifest.json"), encoding="utf-8") as file:
            manifest = json.load(file)
        manifest["compatibility"] = {"platforms": [PLATFORMS[runtime.split("-")[0]]]}
        if runtime.startswith("win"):
            manifest["server"]["entry_point"] += ".exe"
            manifest["server"]["mcp_config"]["command"] += ".exe"
        with open(os.path.join(folder, "manifest.json"), "w", encoding="utf-8") as file:
            json.dump(manifest, file, indent=2)
        package = os.path.join(os.path.abspath(output), f"purple-pen-{runtime}.mcpb")
        os.makedirs(output, exist_ok=True)
        mcpb("pack", folder, package)
        return package


def try_out(package):
    """Unpacks the package, starts the server as Claude does, and exports a PDF."""
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as folder:
        installed = os.path.join(folder, "installed")
        mcpb("unpack", package, installed)
        with open(os.path.join(installed, "manifest.json"), encoding="utf-8") as file:
            command = json.load(file)["server"]["mcp_config"]["command"].replace("${__dirname}", installed)
        event = os.path.join(folder, "marymoor.ppen")
        shutil.copy(os.path.join(TEST_FILES, "marymoor.ppen"), event)
        shutil.copy(os.path.join(TEST_FILES, "marymoor.ocd"), os.path.join(folder, "Marymoor.ocd"))
        pdfs = os.path.join(folder, "pdf")
        os.mkdir(pdfs)

        # Without DOTNET_ROOT and PATH, an installed .NET can't hide that something is missing from the package.
        environment = {name: value for name, value in os.environ.items() if not name.upper().startswith("DOTNET") and name.upper() != "PATH"}
        server = subprocess.Popen([command], stdin=subprocess.PIPE, stdout=subprocess.PIPE, env=environment, encoding="utf-8")
        try:
            call(server, "initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "build", "version": "1"}})
            send(server, {"method": "notifications/initialized"})
            course = json.loads(call_tool(server, "open_event", path=event)["text"])["courses"][0]["name"]
            image = call_tool(server, "render", course=course)
            call_tool(server, "export_pdf", folder=pdfs, courses=[course])
            sizes = [os.path.getsize(os.path.join(pdfs, name)) for name in os.listdir(pdfs)]
            if image["type"] != "image" or len(sizes) != 1 or sizes[0] < 10000:
                raise SystemExit(f"The package doesn't work: {image['type']}, PDF sizes {sizes}")
        finally:
            server.stdin.close()
            server.wait(30)


def send(server, message):
    """Sends a message to the server."""
    server.stdin.write(json.dumps({"jsonrpc": "2.0", **message}) + "\n")
    server.stdin.flush()


def call(server, method, parameters):
    """Sends a request and returns its result. There is only one request at a time, so the first message with an id is the answer."""
    send(server, {"id": 1, "method": method, "params": parameters})
    for line in server.stdout:
        answer = json.loads(line)
        if "id" in answer:
            if "error" in answer or answer["result"].get("isError"):
                raise SystemExit(f"{method} failed: {line}")
            return answer["result"]
    raise SystemExit("The server stopped.")


def call_tool(server, name, **arguments):
    """Calls a tool of the server and returns the first part of its answer."""
    return call(server, "tools/call", {"name": name, "arguments": arguments})["content"][0]


if __name__ == "__main__":
    package = build(sys.argv[1], sys.argv[2])
    runs_here = PLATFORMS[sys.argv[1].split("-")[0]] == sys.platform
    if runs_here:
        try_out(package)
    print(f"{package}: {os.path.getsize(package) / 1e6:.0f} MB, {'works' if runs_here else 'NOT TRIED, because it is for another system'}")
