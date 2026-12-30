using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;

namespace PurplePen.Mcp
{
    /// <summary>
    /// Implementation of IUserInterface that has no user interface. Messages are collected, so that they can
    /// be reported to the MCP client, and every question is answered with the choice that changes nothing.
    /// </summary>
    public sealed class HeadlessUI : IUserInterface
    {
        private readonly List<string> messages = new List<string>();

        /// <summary>
        /// Returns the messages collected since the last call, and forgets them.
        /// </summary>
        public string[] TakeMessages()
        {
            string[] result = messages.ToArray();
            messages.Clear();
            return result;
        }

        /// <summary>The symbol database of the controller that uses this object.</summary>
        public SymbolDB SymbolDB { get; private set; } = null!;

        public void Initialize(Controller controller, SymbolDB symbolDB)
        {
            SymbolDB = symbolDB;
        }

        public void QueueIdleEvent() { }

        public void PostDelayedAction(Action action)
        {
            action();
        }

        public bool GetCurrentLocation(out PointF location, out float pixelSize)
        {
            location = new PointF();
            pixelSize = 1;
            return false;
        }

        public Task ErrorMessage(string message)
        {
            messages.Add(message);
            return Task.CompletedTask;
        }

        public Task WarningMessage(string message)
        {
            messages.Add(message);
            return Task.CompletedTask;
        }

        public Task InfoMessage(string message)
        {
            messages.Add(message);
            return Task.CompletedTask;
        }

        public Task<bool> OKCancelMessage(string message, bool okDefault)
        {
            messages.Add(message);
            return Task.FromResult(false);
        }

        public Task<bool> YesNoQuestion(string message, bool yesDefault)
        {
            messages.Add(message);
            return Task.FromResult(false);
        }

        public Task<YesNoCancel> YesNoCancelQuestion(string message, bool yesDefault)
        {
            messages.Add(message);
            return Task.FromResult(YesNoCancel.Cancel);
        }

        public Task<YesNoCancel> MovingSharedControl(string controlCode, string otherCourses)
        {
            return Task.FromResult(YesNoCancel.Cancel);
        }

        public Task<bool> FindMissingMapFile(string missingMapFile)
        {
            messages.Add("Map file not found: " + missingMapFile);
            return Task.FromResult(false);
        }

        public void ShowTopologyView() { }

        public void ShowProgressDialog(bool knownDuration, Action? onCancelPressed = null) { }

        public bool UpdateProgressDialog(string info, double fractionDone)
        {
            return false;
        }

        public void EndProgressDialog() { }
    }
}
