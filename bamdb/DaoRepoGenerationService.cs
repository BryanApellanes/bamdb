using System.Diagnostics;
using Bam;
using Bam.CommandLine;
using Bam.Console;
using Bam.Generators;
using Bam.Logging;

namespace BamDb
{
    public class DaoRepoGenerationService
    {
        private readonly ILogger _logger;
        private readonly HashSet<string> _builtProjects = new(StringComparer.OrdinalIgnoreCase);

        private readonly ITypeAssemblyLocator _typeAssemblyLocator;

        public DaoRepoGenerationService(ILogger logger)
            : this(logger, DaoRepoGenerationContext.DefaultConfiguration, new MsBuildTypeAssemblyLocator())
        {
        }

        public DaoRepoGenerationService(ILogger logger, string configuration, ITypeAssemblyLocator typeAssemblyLocator)
        {
            _logger = logger;
            Configuration = configuration;
            _typeAssemblyLocator = typeAssemblyLocator;
        }

        /// <summary>
        /// The build configuration each project is built in, and whose output the generator loads.
        /// </summary>
        public string Configuration { get; }

        public void RegenerateAll(string rootDirectory)
        {
            DirectoryInfo rootDir = new DirectoryInfo(rootDirectory);
            if (!rootDir.Exists)
            {
                Message.PrintLine("Directory not found: {0}", ConsoleColor.Red, rootDir.FullName);
                return;
            }

            Message.PrintLine("Scanning for *.dao-repo-gen.yaml in {0}...", rootDir.FullName);

            FileInfo[] configFiles = FindConfigFiles(rootDir);
            if (configFiles.Length == 0)
            {
                Message.PrintLine("No *.dao-repo-gen.yaml files found.");
                return;
            }

            Message.PrintLine("Found {0} config file(s).", configFiles.Length);
            Message.PrintLine();

            for (int i = 0; i < configFiles.Length; i++)
            {
                FileInfo configFile = configFiles[i];
                Message.PrintLine("[{0}/{1}] {2}", i + 1, configFiles.Length, configFile.Name);

                try
                {
                    ProcessConfigFile(configFile);
                }
                catch (Exception ex)
                {
                    _logger.Error("Error processing {0}: {1}", ex, configFile.Name);
                    Message.PrintLine("  Error: {0}", ConsoleColor.Red, ex.Message);
                }

                Message.PrintLine();
            }
        }

        private void ProcessConfigFile(FileInfo configFile)
        {
            DaoRepoGenerationConfig config = DaoRepoGenerationConfig.ReadFrom(configFile);
            DaoRepoGenerationContext context = new DaoRepoGenerationContext(config, configFile, Configuration, _typeAssemblyLocator);

            if (context.ProjectFile == null)
            {
                _logger.Warning("No .csproj found walking up from {0}", configFile.Directory!.FullName);
                Message.PrintLine("  Skipping: no .csproj found.", ConsoleColor.Yellow);
                return;
            }

            Message.PrintLine("  Project: {0}", context.ProjectFile.FullName);

            if (!BuildProject(context.ProjectFile.FullName))
            {
                Message.PrintLine("  Skipping: build failed.", ConsoleColor.Red);
                return;
            }

            EnsureTypeAssemblyExists(context);

            DaoRepoGenerationConfig resolvedConfig = context.ToResolvedConfig();
            Message.PrintLine("  Generating DAO source to {0}", resolvedConfig.WriteSourceTo);

            HandlebarsSchemaRepositoryGenerator generator = new HandlebarsSchemaRepositoryGenerator(resolvedConfig, _logger);
            generator.GenerateSource();

            OutputWarnings(generator);
            Message.PrintLine("  Done.", ConsoleColor.Green);
        }

        private bool BuildProject(string projectPath)
        {
            if (_builtProjects.Contains(projectPath))
            {
                Message.PrintLine("  Building project... (already built, skipping)");
                return true;
            }

            Message.PrintLine("  Building project...");

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"build \"{projectPath}\" -c {Configuration}",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            ProcessOutput output = startInfo.Run();

            if (output.ExitCode != 0)
            {
                _logger.Error("Build failed for {0}:\n{1}", projectPath, output.StandardError);
                return false;
            }

            _builtProjects.Add(projectPath);
            Message.PrintLine("  Build succeeded.");
            return true;
        }

        /// <summary>
        /// Finds every <c>*.dao-repo-gen.yaml</c> under <paramref name="rootDir"/>, skipping anything under a <c>bin</c> or
        /// <c>obj</c> directory: those are build-output copies, not configs (bamtk#330 put build output inside the checkout).
        /// </summary>
        public static FileInfo[] FindConfigFiles(DirectoryInfo rootDir)
        {
            string root = rootDir.FullName.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return rootDir.GetFiles("*.dao-repo-gen.yaml", SearchOption.AllDirectories)
                .Where(file => !IsUnderBuildOutput(Path.GetRelativePath(root, file.DirectoryName!)))
                .OrderBy(file => file.FullName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static bool IsUnderBuildOutput(string relativeDirectory)
        {
            string[] segments = relativeDirectory.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            return segments.Any(segment => string.Equals(segment, "bin", StringComparison.OrdinalIgnoreCase) || string.Equals(segment, "obj", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Fails when the project's build output isn't where MSBuild says it is, rather than generating from nothing or
        /// from a DLL another build left behind.
        /// </summary>
        public static void EnsureTypeAssemblyExists(DaoRepoGenerationContext context)
        {
            if (!File.Exists(context.ResolvedTypeAssembly))
            {
                throw new FileNotFoundException(
                    $"TypeAssembly not found at {context.ResolvedTypeAssembly}: build {context.ProjectFile?.FullName ?? context.ConfigFile.FullName} in {context.Configuration} first.",
                    context.ResolvedTypeAssembly);
            }
        }

        private void OutputWarnings(HandlebarsSchemaRepositoryGenerator generator)
        {
            if (generator.Warnings.MissingKeyColumns.Length > 0)
            {
                Message.PrintLine("  Missing key/id columns:", ConsoleColor.Yellow);
                foreach (var kc in generator.Warnings.MissingKeyColumns)
                {
                    Message.PrintLine("    {0}", ConsoleColor.DarkYellow, kc.TableClassName);
                }
            }

            if (generator.Warnings.MissingForeignKeyColumns.Length > 0)
            {
                Message.PrintLine("  Missing ForeignKey columns:", ConsoleColor.Cyan);
                foreach (var fkc in generator.Warnings.MissingForeignKeyColumns)
                {
                    Message.PrintLine("    {0}.{1}", ConsoleColor.DarkCyan, fkc.TableClassName, fkc.Name);
                }
            }

            if (generator.TypeSchemaWarnings.Count > 0)
            {
                foreach (var warning in generator.TypeSchemaWarnings)
                {
                    Message.PrintLine("  {0}", ConsoleColor.Yellow, warning.ToString());
                }
            }
        }
    }
}
