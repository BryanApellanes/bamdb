using BamDb;
using Bam.DependencyInjection;
using Bam.Generators;
using Bam.Test;

namespace BamDb.Tests
{
    /// <summary>
    /// bamtk#330: DAO generation must load the assembly the project's own build produced, in the configuration asked for,
    /// and fail clearly when it isn't there, never fall back to a fixed path another checkout or an older build wrote.
    /// </summary>
    [UnitTestMenu("DaoRepoGenerationContext Should", Selector = "drgcs")]
    public class DaoRepoGenerationContextShould : UnitTestMenuContainer
    {
        public DaoRepoGenerationContextShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
        {
        }

        [UnitTest]
        public void AskTheLocatorForTheProjectsOutputInTheGivenConfiguration()
        {
            When.A<RecordingTypeAssemblyLocator>("resolves a config file under a project in Release",
                new RecordingTypeAssemblyLocator(),
                (locator) =>
                {
                    DirectoryInfo projectDir = NewTempDirectory();
                    File.WriteAllText(Path.Combine(projectDir.FullName, "sample.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    DirectoryInfo configDir = projectDir.CreateSubdirectory("Data");
                    FileInfo configFile = new FileInfo(Path.Combine(configDir.FullName, "sample.dao-repo-gen.yaml"));
                    DaoRepoGenerationConfig config = new DaoRepoGenerationConfig { TypeAssembly = "~/.bam/build/Debug/sample/net10.0/sample.dll", WriteSourceTo = "./Generated" };

                    DaoRepoGenerationContext context = new DaoRepoGenerationContext(config, configFile, "Release", locator);
                    return new LocateOutcome(context.ResolvedTypeAssembly, context.Configuration, locator.ProjectPath, locator.Configuration, Path.Combine(projectDir.FullName, "sample.csproj"));
                })
            .TheTest
            .ShouldPass<LocateOutcome>((because, outcome) =>
            {
                because.ItsTrue("the resolved assembly is the locator's answer", outcome.ResolvedTypeAssembly == RecordingTypeAssemblyLocator.Answer);
                because.ItsTrue("the locator was asked about the discovered project", string.Equals(outcome.LocatorProject, outcome.ExpectedProject, StringComparison.OrdinalIgnoreCase));
                because.ItsTrue("the locator was asked for Release", outcome.LocatorConfiguration == "Release");
                because.ItsTrue("the context reports Release", outcome.ContextConfiguration == "Release");
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void UseAnAbsoluteOrHomeTypeAssemblyAsWritten()
        {
            // The no-project branch of the context resolves the config's TypeAssembly with this method. (A context-level
            // test can't guarantee "no project": DiscoverProject walks up past the temp folder, which may hold a csproj.)
            When.A<FileInfo>("resolves absolute and ~/ TypeAssembly values",
                new FileInfo(Path.Combine(Path.GetTempPath(), "bamdb-tests", "c", "y.dao-repo-gen.yaml")),
                (configFile) =>
                {
                    string absolute = Path.Combine(Path.GetTempPath(), "bamdb-tests", "given.dll");
                    return new FallbackOutcome(
                        DaoRepoGenerationContext.ResolveConfigTypeAssembly(configFile, absolute), absolute,
                        DaoRepoGenerationContext.ResolveConfigTypeAssembly(configFile, "~/lib/lib.dll"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "lib", "lib.dll"));
                })
            .TheTest
            .ShouldPass<FallbackOutcome>((because, outcome) =>
            {
                because.ItsTrue("an absolute path is used as written", outcome.Absolute == outcome.ExpectedAbsolute);
                because.ItsTrue($"~/ is the home directory ({outcome.Home})", string.Equals(Path.GetFullPath(outcome.Home), Path.GetFullPath(outcome.ExpectedHome), StringComparison.OrdinalIgnoreCase));
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void FailClearlyWhenTheBuiltAssemblyIsMissing()
        {
            When.A<RecordingTypeAssemblyLocator>("checks for an assembly that was never built",
                new RecordingTypeAssemblyLocator(),
                (locator) =>
                {
                    DirectoryInfo projectDir = NewTempDirectory();
                    File.WriteAllText(Path.Combine(projectDir.FullName, "missing.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    FileInfo configFile = new FileInfo(Path.Combine(projectDir.FullName, "missing.dao-repo-gen.yaml"));
                    DaoRepoGenerationConfig config = new DaoRepoGenerationConfig { WriteSourceTo = "./Generated" };
                    DaoRepoGenerationContext context = new DaoRepoGenerationContext(config, configFile, "Release", locator);

                    try
                    {
                        DaoRepoGenerationService.EnsureTypeAssemblyExists(context);
                        return new MissingOutcome(false, string.Empty, string.Empty);
                    }
                    catch (FileNotFoundException ex)
                    {
                        return new MissingOutcome(true, ex.Message, ex.FileName ?? string.Empty);
                    }
                })
            .TheTest
            .ShouldPass<MissingOutcome>((because, outcome) =>
            {
                because.ItsTrue("a missing assembly throws", outcome.Threw);
                because.ItsTrue("the message names the expected path", outcome.Message.Contains(RecordingTypeAssemblyLocator.Answer));
                because.ItsTrue("the message names the configuration", outcome.Message.Contains("Release"));
                because.ItsTrue("the exception carries the path", outcome.FileName == RecordingTypeAssemblyLocator.Answer);
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void LocateAProjectsReleaseOutputThroughMsBuild()
        {
            When.A<MsBuildTypeAssemblyLocator>("asks MSBuild for a minimal project's Release TargetPath",
                new MsBuildTypeAssemblyLocator(),
                (locator) =>
                {
                    DirectoryInfo projectDir = NewTempDirectory();
                    FileInfo projectFile = new FileInfo(Path.Combine(projectDir.FullName, "locatable.csproj"));
                    File.WriteAllText(projectFile.FullName, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
                    string expected = Path.Combine(projectDir.FullName, "bin", "Release", "net10.0", "locatable.dll");
                    return new MsBuildOutcome(locator.Locate(projectFile, "Release"), expected);
                })
            .TheTest
            .ShouldPass<MsBuildOutcome>((because, outcome) =>
            {
                because.ItsTrue($"MSBuild reports the project's own Release output ({outcome.Located})", string.Equals(outcome.Located, outcome.Expected, StringComparison.OrdinalIgnoreCase));
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void ResolveARelativeTypeAssemblyAgainstTheConfigFile()
        {
            When.A<FileInfo>("resolves ../ against the config file's directory",
                new FileInfo(Path.Combine(Path.GetTempPath(), "bamdb-tests", "a", "b", "x.dao-repo-gen.yaml")),
                (configFile) => new RelativeOutcome(
                    DaoRepoGenerationContext.ResolveConfigTypeAssembly(configFile, "../lib/bin/Debug/net10.0/lib.dll"),
                    Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bamdb-tests", "a", "lib", "bin", "Debug", "net10.0", "lib.dll"))))
            .TheTest
            .ShouldPass<RelativeOutcome>((because, outcome) =>
            {
                because.ItsTrue($"../ is relative to the config file ({outcome.Resolved})", string.Equals(outcome.Resolved, outcome.Expected, StringComparison.OrdinalIgnoreCase));
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void SkipConfigCopiesUnderBinAndObj()
        {
            When.A<DirectoryInfo>("scans a tree with configs in source, bin/ and obj/",
                NewTempDirectory(),
                (root) =>
                {
                    DirectoryInfo source = root.CreateSubdirectory(Path.Combine("proj", "Data"));
                    DirectoryInfo bin = root.CreateSubdirectory(Path.Combine("proj", "bin", "Release", "net10.0", "Data"));
                    DirectoryInfo obj = root.CreateSubdirectory(Path.Combine("proj", "obj", "Debug"));
                    string kept = Path.Combine(source.FullName, "a.dao-repo-gen.yaml");
                    File.WriteAllText(kept, "TypeAssembly: x");
                    File.WriteAllText(Path.Combine(bin.FullName, "a.dao-repo-gen.yaml"), "TypeAssembly: x");
                    File.WriteAllText(Path.Combine(obj.FullName, "b.dao-repo-gen.yaml"), "TypeAssembly: x");
                    FileInfo[] found = DaoRepoGenerationService.FindConfigFiles(root);
                    return new ScanOutcome(found.Length, found.Length == 1 ? found[0].FullName : string.Empty, kept);
                })
            .TheTest
            .ShouldPass<ScanOutcome>((because, outcome) =>
            {
                because.ItsTrue($"only the source config is found ({outcome.Count})", outcome.Count == 1);
                because.ItsTrue("the found config is the source one", string.Equals(outcome.Found, outcome.Expected, StringComparison.OrdinalIgnoreCase));
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void LocateAProjectNamedAsTheTypeAssemblyInTheGivenConfiguration()
        {
            When.A<RecordingTypeAssemblyLocator>("resolves a TypeAssembly that names a .csproj, in Release",
                new RecordingTypeAssemblyLocator(),
                (locator) =>
                {
                    FileInfo configFile = new FileInfo(Path.Combine(Path.GetTempPath(), "bamdb-tests", "d", "Data", "z.dao-repo-gen.yaml"));
                    string resolved = DaoRepoGenerationContext.ResolveTypeAssembly(configFile, "../lib/lib.csproj", "Release", locator);
                    string dll = Path.Combine(Path.GetTempPath(), "bamdb-tests", "given.dll");
                    string passedThrough = DaoRepoGenerationContext.ResolveTypeAssembly(configFile, dll, "Release", new RecordingTypeAssemblyLocator());
                    return new ProjectTypeAssemblyOutcome(resolved, locator.ProjectPath, locator.Configuration,
                        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bamdb-tests", "d", "lib", "lib.csproj")), passedThrough, dll);
                })
            .TheTest
            .ShouldPass<ProjectTypeAssemblyOutcome>((because, outcome) =>
            {
                because.ItsTrue("a .csproj resolves to the locator's answer", outcome.Resolved == RecordingTypeAssemblyLocator.Answer);
                because.ItsTrue("the locator was asked about the project, relative to the config", string.Equals(outcome.LocatorProject, outcome.ExpectedProject, StringComparison.OrdinalIgnoreCase));
                because.ItsTrue("the locator was asked for Release", outcome.LocatorConfiguration == "Release");
                because.ItsTrue("a DLL path is used as written", outcome.PassedThrough == outcome.GivenDll);
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void BuildAndLoadTheProjectTheConfigNamesNotTheOneItSitsIn()
        {
            When.A<RecordingTypeAssemblyLocator>("resolves a config hosted under one project whose TypeAssembly names another (bamdb#9)",
                new RecordingTypeAssemblyLocator(),
                (locator) =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    DirectoryInfo host = root.CreateSubdirectory("host");
                    File.WriteAllText(Path.Combine(host.FullName, "host.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    DirectoryInfo named = root.CreateSubdirectory("named");
                    string namedProject = Path.Combine(named.FullName, "named.csproj");
                    File.WriteAllText(namedProject, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    DirectoryInfo configDir = host.CreateSubdirectory("DaoRepoGenerationConfig");
                    FileInfo configFile = new FileInfo(Path.Combine(configDir.FullName, "named.dao-repo-gen.yaml"));
                    DaoRepoGenerationConfig config = new DaoRepoGenerationConfig { TypeAssembly = "../../named/named.csproj", WriteSourceTo = "./Generated" };

                    DaoRepoGenerationContext context = new DaoRepoGenerationContext(config, configFile, "Release", locator);
                    DaoRepoGenerationContext withDll = new DaoRepoGenerationContext(new DaoRepoGenerationConfig { TypeAssembly = "../../named/bin/named.dll", WriteSourceTo = "./Generated" }, configFile, "Release", new RecordingTypeAssemblyLocator());
                    return new NamedProjectOutcome(context.ProjectFile?.FullName, namedProject, locator.ProjectPath, context.ResolvedTypeAssembly, withDll.ProjectFile?.FullName, Path.Combine(host.FullName, "host.csproj"));
                })
            .TheTest
            .ShouldPass<NamedProjectOutcome>((because, outcome) =>
            {
                because.ItsTrue($"the project is the one the config names ({outcome.Project})", string.Equals(outcome.Project, outcome.ExpectedProject, StringComparison.OrdinalIgnoreCase));
                because.ItsTrue("the locator is asked about that project, so it's the one built and loaded", string.Equals(outcome.LocatorProject, outcome.ExpectedProject, StringComparison.OrdinalIgnoreCase));
                because.ItsTrue("the type assembly is that project's output", outcome.ResolvedTypeAssembly == RecordingTypeAssemblyLocator.Answer);
                because.ItsTrue($"a DLL TypeAssembly still uses the project the config sits in ({outcome.DllProject})", string.Equals(outcome.DllProject, outcome.HostProject, StringComparison.OrdinalIgnoreCase));
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void FailClearlyWhenTheNamedProjectIsMissing()
        {
            When.A<RecordingTypeAssemblyLocator>("resolves a config whose TypeAssembly names a project that doesn't exist (bamdb#9)",
                new RecordingTypeAssemblyLocator(),
                (locator) =>
                {
                    DirectoryInfo host = NewTempDirectory();
                    File.WriteAllText(Path.Combine(host.FullName, "host.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    FileInfo configFile = new FileInfo(Path.Combine(host.FullName, "missing.dao-repo-gen.yaml"));
                    DaoRepoGenerationConfig config = new DaoRepoGenerationConfig { TypeAssembly = "../gone/gone.csproj", WriteSourceTo = "./Generated" };
                    try
                    {
                        DaoRepoGenerationContext context = new DaoRepoGenerationContext(config, configFile, "Debug", locator);
                        return new MissingOutcome(false, context.ProjectFile?.FullName ?? string.Empty, string.Empty);
                    }
                    catch (FileNotFoundException ex)
                    {
                        return new MissingOutcome(true, ex.Message, ex.FileName ?? string.Empty);
                    }
                })
            .TheTest
            .ShouldPass<MissingOutcome>((because, outcome) =>
            {
                because.ItsTrue($"it fails rather than falling back to the project the config sits in ({outcome.Message})", outcome.Threw);
                because.ItsTrue("the error names the missing project", outcome.FileName.EndsWith("gone.csproj", StringComparison.OrdinalIgnoreCase) && outcome.Message.Contains("gone.csproj", StringComparison.Ordinal));
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void ResolveABareOrBackslashProjectAgainstTheConfigFile()
        {
            When.A<RecordingTypeAssemblyLocator>("resolves lib.csproj and ..\\named\\named.csproj relative to the config, not the current directory (bamdb#9)",
                new RecordingTypeAssemblyLocator(),
                (locator) =>
                {
                    DirectoryInfo root = NewTempDirectory();
                    DirectoryInfo host = root.CreateSubdirectory("host");
                    File.WriteAllText(Path.Combine(host.FullName, "host.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    DirectoryInfo configDir = host.CreateSubdirectory("Data");
                    string beside = Path.Combine(configDir.FullName, "beside.csproj");
                    File.WriteAllText(beside, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    string named = Path.Combine(root.CreateSubdirectory("named").FullName, "named.csproj");
                    File.WriteAllText(named, "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    FileInfo configFile = new FileInfo(Path.Combine(configDir.FullName, "x.dao-repo-gen.yaml"));

                    DaoRepoGenerationContext bare = new DaoRepoGenerationContext(new DaoRepoGenerationConfig { TypeAssembly = "beside.csproj", WriteSourceTo = "./Generated" }, configFile, "Debug", locator);
                    DaoRepoGenerationContext backslash = new DaoRepoGenerationContext(new DaoRepoGenerationConfig { TypeAssembly = "..\\..\\named\\named.csproj", WriteSourceTo = "./Generated" }, configFile, "Debug", new RecordingTypeAssemblyLocator());
                    RecordingTypeAssemblyLocator direct = new RecordingTypeAssemblyLocator();
                    DaoRepoGenerationContext.ResolveTypeAssembly(configFile, "..\\..\\named\\named.csproj", "Debug", direct);
                    return new RelativeProjectOutcome(bare.ProjectFile?.FullName, beside, backslash.ProjectFile?.FullName, named, direct.ProjectPath);
                })
            .TheTest
            .ShouldPass<RelativeProjectOutcome>((because, outcome) =>
            {
                because.ItsTrue($"a bare project name is the one beside the config ({outcome.Bare})", string.Equals(outcome.Bare, outcome.ExpectedBare, StringComparison.OrdinalIgnoreCase));
                because.ItsTrue($"a backslash path is relative to the config ({outcome.Backslash})", string.Equals(outcome.Backslash, outcome.ExpectedNamed, StringComparison.OrdinalIgnoreCase));
                because.ItsTrue($"ResolveTypeAssembly asks the locator about the same project ({outcome.Located})", string.Equals(outcome.Located, outcome.ExpectedNamed, StringComparison.OrdinalIgnoreCase));
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        private sealed record RelativeProjectOutcome(string? Bare, string ExpectedBare, string? Backslash, string ExpectedNamed, string? Located);

        private sealed record NamedProjectOutcome(string? Project, string ExpectedProject, string? LocatorProject, string ResolvedTypeAssembly, string? DllProject, string HostProject);

        [UnitTest]
        public void RefuseATypeAssemblyUnderTheSharedBuildFolder()
        {
            When.A<SharedOutputLocator>("resolves to a DLL under ~/.bam/build, through a project and as written",
                new SharedOutputLocator(),
                (locator) =>
                {
                    DirectoryInfo projectDir = NewTempDirectory();
                    File.WriteAllText(Path.Combine(projectDir.FullName, "shared.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
                    FileInfo configFile = new FileInfo(Path.Combine(projectDir.FullName, "shared.dao-repo-gen.yaml"));
                    DaoRepoGenerationConfig config = new DaoRepoGenerationConfig { WriteSourceTo = "./Generated" };
                    string contextMessage = string.Empty;
                    try
                    {
                        new DaoRepoGenerationContext(config, configFile, "Debug", locator);
                    }
                    catch (InvalidOperationException ex)
                    {
                        contextMessage = ex.Message;
                    }

                    string writtenMessage = string.Empty;
                    try
                    {
                        DaoRepoGenerationContext.ResolveTypeAssembly(configFile, "~/.bam/build/Debug/x/net10.0/x.dll", "Debug", locator);
                    }
                    catch (InvalidOperationException ex)
                    {
                        writtenMessage = ex.Message;
                    }

                    string elsewhere = DaoRepoGenerationContext.EnsureNotSharedBuildOutput(Path.Combine(SharedOutputLocator.Home, ".bam", "buildings", "x.dll"), SharedOutputLocator.Home);
                    return new SharedOutcome(contextMessage, writtenMessage, elsewhere);
                })
            .TheTest
            .ShouldPass<SharedOutcome>((because, outcome) =>
            {
                because.ItsTrue("a located DLL under ~/.bam/build is refused", outcome.ContextMessage.Contains("bamtk#330"));
                because.ItsTrue("a config DLL under ~/.bam/build is refused", outcome.WrittenMessage.Contains("bamtk#330"));
                because.ItsTrue("a sibling folder that only starts with 'build' is allowed", outcome.Elsewhere.EndsWith("x.dll"));
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        [UnitTest]
        public void ResolveTheGenerateSchemaRepositoryTypeAssemblyFromItsArguments()
        {
            When.A<RecordingTypeAssemblyLocator>("resolves --gsr's TypeAssembly with and without --config and --configuration",
                new RecordingTypeAssemblyLocator(),
                (locator) =>
                {
                    string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    string defaultConfigDir = new FileInfo(DaoRepoGenerationConfig.DefaultFilePath).Directory!.FullName;

                    // No --config: ~/ resolves (the bug was skipping resolution, leaving "~/..." for File.Exists).
                    string noConfigHome = BamDbMenuContainer.ResolveGenerateSchemaRepositoryTypeAssembly(null, null, "~/lib/lib.dll", locator);
                    // No --config: ../ is relative to the default config file's directory.
                    string noConfigRelative = BamDbMenuContainer.ResolveGenerateSchemaRepositoryTypeAssembly(null, null, "../lib/lib.dll", locator);
                    // No --configuration: a project is located in the default configuration.
                    BamDbMenuContainer.ResolveGenerateSchemaRepositoryTypeAssembly(null, null, "../lib/lib.csproj", locator);
                    string? defaultConfiguration = locator.Configuration;
                    // --config and --configuration: the project is relative to that config, in that configuration.
                    string configFile = Path.Combine(Path.GetTempPath(), "bamdb-tests", "e", "Data", "c.dao-repo-gen.yaml");
                    string located = BamDbMenuContainer.ResolveGenerateSchemaRepositoryTypeAssembly(configFile, "Release", "../lib/lib.csproj", locator);

                    return new GsrOutcome(
                        noConfigHome, Path.Combine(home, "lib", "lib.dll"),
                        noConfigRelative, Path.GetFullPath(Path.Combine(defaultConfigDir, "..", "lib", "lib.dll")),
                        defaultConfiguration,
                        located, locator.ProjectPath, locator.Configuration,
                        Path.GetFullPath(Path.Combine(Path.GetTempPath(), "bamdb-tests", "e", "lib", "lib.csproj")));
                })
            .TheTest
            .ShouldPass<GsrOutcome>((because, outcome) =>
            {
                because.ItsTrue($"without --config, ~/ is resolved ({outcome.NoConfigHome})", string.Equals(Path.GetFullPath(outcome.NoConfigHome), Path.GetFullPath(outcome.ExpectedHome), StringComparison.OrdinalIgnoreCase));
                because.ItsTrue($"without --config, ../ is relative to the default config ({outcome.NoConfigRelative})", string.Equals(outcome.NoConfigRelative, outcome.ExpectedRelative, StringComparison.OrdinalIgnoreCase));
                because.ItsTrue("without --configuration, the project is located in Debug", outcome.DefaultConfiguration == DaoRepoGenerationContext.DefaultConfiguration);
                because.ItsTrue("with --config, the project is the locator's answer", outcome.Located == RecordingTypeAssemblyLocator.Answer);
                because.ItsTrue("with --config, the project is relative to that config", string.Equals(outcome.LocatorProject, outcome.ExpectedProject, StringComparison.OrdinalIgnoreCase));
                because.ItsTrue("with --configuration, the locator is asked for Release", outcome.LocatorConfiguration == "Release");
            })
            .SoBeHappy()
            .UnlessItFailed();
        }

        private static DirectoryInfo NewTempDirectory()
        {
            DirectoryInfo dir = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "bamdb-tests", Guid.NewGuid().ToString("N")));
            dir.Create();
            return dir;
        }

        private sealed class RecordingTypeAssemblyLocator : ITypeAssemblyLocator
        {
            public static readonly string Answer = Path.Combine(Path.GetTempPath(), "bamdb-tests", "located", "never-built.dll");

            public string? ProjectPath { get; private set; }

            public string? Configuration { get; private set; }

            public string Locate(FileInfo projectFile, string configuration)
            {
                ProjectPath = projectFile.FullName;
                Configuration = configuration;
                return Answer;
            }
        }

        private sealed record LocateOutcome(string ResolvedTypeAssembly, string ContextConfiguration, string? LocatorProject, string? LocatorConfiguration, string ExpectedProject);

        private sealed record FallbackOutcome(string Absolute, string ExpectedAbsolute, string Home, string ExpectedHome);

        private sealed record MissingOutcome(bool Threw, string Message, string FileName);

        private sealed record MsBuildOutcome(string Located, string Expected);

        private sealed record RelativeOutcome(string Resolved, string Expected);

        private sealed class SharedOutputLocator : ITypeAssemblyLocator
        {
            public static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            public string Locate(FileInfo projectFile, string configuration)
            {
                return Path.Combine(Home, ".bam", "build", configuration, "shared", "net10.0", "shared.dll");
            }
        }

        private sealed record SharedOutcome(string ContextMessage, string WrittenMessage, string Elsewhere);

        private sealed record GsrOutcome(string NoConfigHome, string ExpectedHome, string NoConfigRelative, string ExpectedRelative, string? DefaultConfiguration, string Located, string? LocatorProject, string? LocatorConfiguration, string ExpectedProject);

        private sealed record ScanOutcome(int Count, string Found, string Expected);

        private sealed record ProjectTypeAssemblyOutcome(string Resolved, string? LocatorProject, string? LocatorConfiguration, string ExpectedProject, string PassedThrough, string GivenDll);
    }
}
