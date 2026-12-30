using System.Threading;
using PurplePen.PdfConverter;

namespace PurplePen.Mcp
{
    /// <summary>
    /// Converts PDF maps into bitmaps with the PdfConverter library.
    /// </summary>
    public sealed class PdfMapConverter : IPdfConverter
    {
        public void Convert(float dpi, string sourcePdfFileName, string destinationPngFileName)
        {
            PdfConversion.Convert(dpi, sourcePdfFileName, destinationPngFileName);
        }
    }

    /// <summary>
    /// Waits for the conversion of a PDF map, which runs on another thread and may finish before the wait begins.
    /// </summary>
    public sealed class PdfLoadingWait : IPdfLoadingStatus
    {
        private readonly ManualResetEventSlim completed = new ManualResetEventSlim();

        public bool ShowLoadingStatus(string fileName)
        {
            completed.Wait();
            return true;    // not canceled; the caller checks if the conversion succeeded
        }

        public void LoadingComplete(bool success, string errorMessage)
        {
            completed.Set();
        }
    }
}
