namespace CleanHome.Core.Abstractions
{
    public interface IStorage
    {
        string DataDirectory { get; }
        string CacheDirectory { get; }

        string ReadText(string relativeFileName);
        bool WriteTextAtomic(string relativeFileName, string content);
        bool DeleteCacheFile(string relativeFileName);
    }
}
