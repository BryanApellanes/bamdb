using Bam;
using Bam.Generators;

namespace BamDb
{
    /// <summary>
    /// Wraps a raw <see cref="DaoRepoGenerationConfig"/> with resolved runtime paths.
    /// The original config (from yaml) is never mutated; all path resolution lives here.
    /// </summary>
    public class DaoRepoGenerationContext
    {
        /// <summary>
        /// The configuration DAO generation builds and loads when none is given.
        /// </summary>
        public const string DefaultConfiguration = "Debug";

        public DaoRepoGenerationContext(DaoRepoGenerationConfig config, FileInfo configFile)
            : this(config, configFile, DefaultConfiguration, new MsBuildTypeAssemblyLocator())
        {
        }

        /// <summary>
        /// Resolves the context's paths. The project is the one the config's TypeAssembly names, when it names a
        /// <c>.csproj</c> (bamdb#9: a config hosted under another project, as bamdb's own are, describes the project it names,
        /// not the one it sits in); otherwise the one found walking up from the config file. With a project, the type
        /// assembly is that project's own build output for <paramref name="configuration"/>, as
        /// <paramref name="typeAssemblyLocator"/> reports it (bamtk#330: never a fixed path pattern, which can name another
        /// checkout's or a stale DLL). With no project file, the config's TypeAssembly is used as written.
        /// </summary>
        public DaoRepoGenerationContext(DaoRepoGenerationConfig config, FileInfo configFile, string configuration, ITypeAssemblyLocator typeAssemblyLocator)
        {
            if (string.IsNullOrWhiteSpace(configuration))
            {
                throw new ArgumentException("A build configuration is required.", nameof(configuration));
            }

            OriginalConfig = config;
            ConfigFile = configFile;
            Configuration = configuration;
            ProjectFile = NamedProject(configFile, config.TypeAssembly) ?? DiscoverProject(configFile);
            ResolvedWriteSourceTo = ResolveWriteSourceTo(configFile, config.WriteSourceTo);
            ResolvedTypeAssembly = ProjectFile != null
                ? EnsureNotSharedBuildOutput(typeAssemblyLocator.Locate(ProjectFile, configuration))
                : ResolveTypeAssembly(configFile, config.TypeAssembly, configuration, typeAssemblyLocator);
        }

        public string Configuration { get; }

        public DaoRepoGenerationConfig OriginalConfig { get; }

        public FileInfo ConfigFile { get; }

        public FileInfo? ProjectFile { get; }

        public string ResolvedWriteSourceTo { get; }

        public string ResolvedTypeAssembly { get; }

        /// <summary>
        /// Creates a new <see cref="DaoRepoGenerationConfig"/> with resolved absolute paths,
        /// suitable for passing to <see cref="HandlebarsSchemaRepositoryGenerator"/>.
        /// The original config is not mutated.
        /// </summary>
        public DaoRepoGenerationConfig ToResolvedConfig()
        {
            return new DaoRepoGenerationConfig
            {
                TypeAssembly = ResolvedTypeAssembly,
                SchemaName = OriginalConfig.SchemaName,
                FromNamespace = OriginalConfig.FromNamespace,
                WriteSourceTo = ResolvedWriteSourceTo,
                CheckForIds = OriginalConfig.CheckForIds,
                UseAsync = OriginalConfig.UseAsync,
                UseInheritanceSchema = OriginalConfig.UseInheritanceSchema,
                WarningsAsErrors = OriginalConfig.WarningsAsErrors
            };
        }

        /// <summary>
        /// Resolves a TypeAssembly given in a config file: <c>./</c> and <c>../</c> paths are relative to the config file's
        /// directory (as WriteSourceTo's <c>./</c> is), <c>~/</c> is the home directory, and anything else is used as is.
        /// </summary>
        public static string ResolveConfigTypeAssembly(FileInfo configFile, string typeAssembly)
        {
            if (string.IsNullOrWhiteSpace(typeAssembly))
            {
                return typeAssembly;
            }

            if (typeAssembly.StartsWith("./") || typeAssembly.StartsWith("../"))
            {
                return Path.GetFullPath(Path.Combine(configFile.Directory!.FullName, typeAssembly));
            }

            if (typeAssembly.StartsWith("~/"))
            {
                return new HomePath(typeAssembly).Resolve();
            }

            return typeAssembly;
        }

        /// <summary>
        /// Resolves a config's TypeAssembly for <paramref name="configuration"/>. When it names a <c>.csproj</c>, the locator
        /// reports that project's own output in that configuration (bamtk#330: a config never hard-codes <c>bin/Debug/{tfm}</c>);
        /// otherwise it is a DLL path, resolved by <see cref="ResolveConfigTypeAssembly"/>.
        /// </summary>
        public static string ResolveTypeAssembly(FileInfo configFile, string typeAssembly, string configuration, ITypeAssemblyLocator typeAssemblyLocator)
        {
            if (NamesProject(typeAssembly))
            {
                return EnsureNotSharedBuildOutput(typeAssemblyLocator.Locate(new FileInfo(ResolveConfigProject(configFile, typeAssembly)), configuration));
            }

            return EnsureNotSharedBuildOutput(ResolveConfigTypeAssembly(configFile, typeAssembly));
        }

        /// <summary>
        /// Resolves a project a config's TypeAssembly names. <c>~/</c> is the home directory, a rooted path is used as is, and
        /// any other path (<c>lib.csproj</c>, <c>../lib/lib.csproj</c>, <c>..\lib\lib.csproj</c>) is relative to the config
        /// file's directory, never the current directory: a same-named project there must not be built instead (bamdb#9).
        /// </summary>
        public static string ResolveConfigProject(FileInfo configFile, string project)
        {
            if (string.IsNullOrWhiteSpace(project))
            {
                return project;
            }

            string normalized = project.Replace('\\', '/');
            if (normalized.StartsWith("~/"))
            {
                return new HomePath(normalized).Resolve();
            }

            return Path.GetFullPath(Path.Combine(configFile.Directory!.FullName, normalized));
        }

        private static bool NamesProject(string typeAssembly)
        {
            return !string.IsNullOrWhiteSpace(typeAssembly) && typeAssembly.Trim().EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Refuses a type assembly under the account-wide <c>~/.bam/build</c>: every checkout and worktree writes there, so
        /// the DLL may be another checkout's, stale, or tampered with (bamtk#330). Returns <paramref name="typeAssembly"/>
        /// when it is elsewhere.
        /// </summary>
        public static string EnsureNotSharedBuildOutput(string typeAssembly)
        {
            return EnsureNotSharedBuildOutput(typeAssembly, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }

        /// <summary>
        /// <see cref="EnsureNotSharedBuildOutput(string)"/> against an explicit home directory.
        /// </summary>
        public static string EnsureNotSharedBuildOutput(string typeAssembly, string homeDirectory)
        {
            if (string.IsNullOrWhiteSpace(typeAssembly) || string.IsNullOrWhiteSpace(homeDirectory))
            {
                return typeAssembly;
            }

            string shared = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(homeDirectory, ".bam", "build"))) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(typeAssembly);
            if (full.StartsWith(shared, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"TypeAssembly {full} is under the account-shared {shared}, which any checkout or build can overwrite (bamtk#330). Build the project into its own output (remove its OutputPath override) and load that instead.");
            }

            return typeAssembly;
        }

        private static string ResolveWriteSourceTo(FileInfo configFile, string writeSourceTo)
        {
            if (writeSourceTo.StartsWith("./"))
            {
                return Path.Combine(
                    configFile.Directory!.FullName,
                    writeSourceTo.TruncateFront(2)
                );
            }

            if (writeSourceTo.StartsWith("~/"))
            {
                return new HomePath(writeSourceTo).Resolve();
            }

            return writeSourceTo;
        }

        /// <summary>
        /// The project the config's TypeAssembly names, resolved by <see cref="ResolveConfigProject"/>, or null when it names a
        /// DLL or nothing. A named project that doesn't exist fails here, rather than falling back to whichever
        /// project the config file happens to sit under (bamdb#9).
        /// </summary>
        public static FileInfo? NamedProject(FileInfo configFile, string typeAssembly)
        {
            if (!NamesProject(typeAssembly))
            {
                return null;
            }

            FileInfo project = new FileInfo(ResolveConfigProject(configFile, typeAssembly.Trim()));
            if (!project.Exists)
            {
                throw new FileNotFoundException($"The project {configFile.Name} names as its TypeAssembly doesn't exist: {project.FullName}.", project.FullName);
            }

            return project;
        }

        /// <summary>
        /// Walks up from the config file directory looking for a .csproj file.
        /// </summary>
        private static FileInfo? DiscoverProject(FileInfo configFile)
        {
            DirectoryInfo? dir = configFile.Directory;
            while (dir != null)
            {
                FileInfo[] csprojFiles = dir.GetFiles("*.csproj");
                if (csprojFiles.Length > 0)
                {
                    return csprojFiles[0];
                }

                dir = dir.Parent;
            }

            return null;
        }
    }
}
