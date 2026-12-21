using System.Diagnostics;
using Bam;
using Bam.CommandLine;

namespace BamDb
{
    /// <summary>
    /// Asks MSBuild for a project's <c>TargetPath</c> (<c>dotnet msbuild -getProperty:TargetPath</c>), so the path follows
    /// whatever the project's evaluation says: its configuration, its OutputPath and the target framework. Guessing the
    /// path from a fixed pattern loaded a stale or another checkout's DLL whenever the real output went elsewhere
    /// (bamtk#330).
    /// </summary>
    public class MsBuildTypeAssemblyLocator : ITypeAssemblyLocator
    {
        public string Locate(FileInfo projectFile, string configuration)
        {
            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("msbuild");
            startInfo.ArgumentList.Add(projectFile.FullName);
            startInfo.ArgumentList.Add("-getProperty:TargetPath");
            startInfo.ArgumentList.Add($"-p:Configuration={configuration}");
            startInfo.ArgumentList.Add("-nologo");

            ProcessOutput output = startInfo.Run();
            string targetPath = output.StandardOutput.Trim();
            if (output.ExitCode != 0 || string.IsNullOrEmpty(targetPath))
            {
                throw new InvalidOperationException(
                    $"MSBuild could not report the TargetPath of {projectFile.FullName} ({configuration}), exit code {output.ExitCode}: {output.StandardError.Trim()}");
            }

            return targetPath;
        }
    }
}
