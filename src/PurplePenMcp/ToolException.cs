using System;

namespace PurplePen.Mcp
{
    /// <summary>
    /// A problem that the MCP client should be told about, e.g. a wrong course name. The message is sent to the client.
    /// </summary>
    public sealed class ToolException : Exception
    {
        public ToolException(string message) : base(message) { }
    }
}
