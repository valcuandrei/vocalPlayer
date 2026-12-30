using System.IO;
using System.Net.Http;
using Microsoft.Data.Sqlite;

namespace VocalPlayer.Localization;

/// <summary>A failure we can explain. The message itself stays in English for the error log.</summary>
public sealed class UserException(LocalizedText reason, Exception? inner = null) : Exception(reason.Key, inner)
{
	public UserException(string key, params object?[] values) : this(new LocalizedText(key, values)) { }
	public LocalizedText Reason => reason;
}

/// <summary>Explains failures in the user's language. .NET's own messages are always in English, so they are never shown.</summary>
public static class Errors
{
	private const int SharingViolation = unchecked((int)0x80070020);
	private const int LockViolation = unchecked((int)0x80070021);
	private const int DiskFull = unchecked((int)0x80070070);
	private const int HandleDiskFull = unchecked((int)0x80070027);

	public static LocalizedText Describe(Exception error) => error switch
	{
		UserException known => known.Reason,
		FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException => new("ErrorFileMissing"),
		UnauthorizedAccessException => new("ErrorAccess"),
		InvalidDataException or EndOfStreamException => new("ErrorDamaged"),
		HttpRequestException { StatusCode: { } status } => new("ErrorServer", (int)status),
		HttpRequestException => new("ErrorInternet"),
		IOException { HResult: SharingViolation or LockViolation } => new("ErrorInUse"),
		IOException { HResult: DiskFull or HandleDiskFull } => new("ErrorDiskFull"),
		IOException => new("ErrorFile"),
		SqliteException => new("ErrorStorage"),
		// The code is for whoever has to find the cause.
		_ => new("ErrorUnexpected", $"{error.GetType().Name} 0x{error.HResult:X8}"),
	};
}
