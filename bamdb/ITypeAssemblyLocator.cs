namespace BamDb
{
    /// <summary>
    /// Finds the assembly a project builds, for DAO generation to load its types from.
    /// </summary>
    public interface ITypeAssemblyLocator
    {
        /// <summary>
        /// Returns the full path of the assembly <paramref name="projectFile"/> builds in <paramref name="configuration"/>.
        /// The path is where the build puts it; whether the file exists yet is the caller's check.
        /// </summary>
        string Locate(FileInfo projectFile, string configuration);
    }
}
