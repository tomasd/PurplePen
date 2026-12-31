using System;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PurplePen.Graphics2D;
using PurplePen.MapModel;

namespace PurplePen.Mcp
{
    /// <summary>
    /// MCP server that lets an AI assistant work with Purple Pen event files. Communicates over standard input and output.
    /// </summary>
    public static class Program
    {
        private const string Instructions =
            "Works with orienteering events of Purple Pen. Start with open_event. Typical work: set_print_area for all courses, " +
            "add_layout or copy_layout for titles, logos and tables, find_hidden_details, look at doubtful places with render, apply_cuts, render again, then save_copy and export_pdf. " +
            "The opened file is never changed. Tell the user what you changed and which courses don't fit on the paper.";

        public static async Task Main()
        {
            // Standard output belongs to the MCP protocol, so nothing else may write there.
            Console.SetOut(Console.Error);
            InitializeServices();

            using PurplePenTools tools = new PurplePenTools();
            McpServerOptions options = new McpServerOptions {
                ServerInfo = new Implementation { Name = "purple-pen", Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0" },
                ServerInstructions = Instructions,
                ToolCollection = new McpServerPrimitiveCollection<McpServerTool>()
            };
            foreach (MethodInfo method in typeof(PurplePenTools).GetMethods()) {
                if (method.GetCustomAttribute<McpServerToolAttribute>() != null)
                    options.ToolCollection.Add(McpServerTool.Create(method, tools));
            }

            await using StdioServerTransport transport = new StdioServerTransport("purple-pen");
            await using McpServer server = McpServer.Create(transport, options);
            await server.RunAsync();
        }

        /// <summary>
        /// Registers the services that PurplePenCore needs, and its fonts.
        /// </summary>
        public static void InitializeServices()
        {
            ServiceCollection services = new ServiceCollection();
            services.AddSingleton<IGraphicsBitmapLoader, SkiaBitmapGraphicsLoader>();
            services.AddSingleton<IBitmapGraphicsTargetProvider, SkiaBitmapGraphicsTargetProvider>();
            services.AddSingleton<IFontLoader>(SkiaFontLoader.Instance);
            services.AddSingleton<ITextMetrics, Skia_TextMetrics>();
            services.AddSingleton<IFileLoaderProvider, SkiaFileLoaderProvider>();
            services.AddSingleton<IPdfWriter, PdfWriter>();
            services.AddSingleton<IPdfConverter, PdfMapConverter>();
            services.AddTransient<IPdfLoadingStatus, PdfLoadingWait>();
            Services.RegisterServiceProvider(services.BuildServiceProvider());
            FontDesc.InitializeFonts();
        }
    }
}
