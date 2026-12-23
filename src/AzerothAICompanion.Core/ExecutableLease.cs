namespace AzerothAICompanion.Core;

/// <summary>Keep a portable bundle immutable until its process exits. Assemblies may load lazily.</summary>
public static class ExecutableLease
{
    public static FileStream Acquire(string executable) =>
        new(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
}
