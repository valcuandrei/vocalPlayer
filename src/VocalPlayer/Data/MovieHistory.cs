using System.IO;
using Microsoft.Data.Sqlite;

namespace VocalPlayer.Data;

public sealed record MovieRecord(string Path, TimeSpan Position, TimeSpan Duration, DateTimeOffset LastPlayed, MoviePreferences? Preferences);

/// <summary>Recently played movies with their position and preferences.</summary>
public sealed class MovieHistory : IDisposable
{
	private readonly SqliteConnection _connection;

	public MovieHistory(string path)
	{
		try
		{
			_connection = Open(path);
		}
		catch (SqliteException e) when (e.SqliteErrorCode is 11 or 26) // damaged, or not a database
		{
			File.Move(path, path + ".invalid", overwrite: true);
			_connection = Open(path);
		}
	}

	private static SqliteConnection Open(string path)
	{
		var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
		try
		{
			connection.Open();
			using var command = connection.CreateCommand();
			command.CommandText = """
				CREATE TABLE IF NOT EXISTS movies (
					path TEXT PRIMARY KEY COLLATE NOCASE,
					position INTEGER NOT NULL,
					duration INTEGER NOT NULL,
					last_played INTEGER NOT NULL,
					preferences TEXT NOT NULL
				)
				""";
			command.ExecuteNonQuery();
			return connection;
		}
		catch
		{
			connection.Dispose();
			throw;
		}
	}

	public MovieRecord? Find(string path) => Query("WHERE path = $value", path).FirstOrDefault();

	public IReadOnlyList<MovieRecord> Recent(int count) => Query("ORDER BY last_played DESC LIMIT $value", count);

	public void Save(MovieRecord movie) => Execute(
		"INSERT OR REPLACE INTO movies VALUES ($path, $position, $duration, $played, $preferences)",
		("$path", movie.Path), ("$position", (long)movie.Position.TotalMilliseconds), ("$duration", (long)movie.Duration.TotalMilliseconds),
		("$played", movie.LastPlayed.ToUnixTimeMilliseconds()), ("$preferences", AppSettings.Serialize(movie.Preferences ?? new())));

	public void Remove(string path) => Execute("DELETE FROM movies WHERE path = $path", ("$path", path));

	public void Clear()
	{
		Execute("DELETE FROM movies");
		Execute("VACUUM"); // deleted rows must not stay readable in the file
	}

	private void Execute(string sql, params (string Name, object Value)[] parameters)
	{
		using var command = _connection.CreateCommand();
		command.CommandText = sql;
		foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
		command.ExecuteNonQuery();
	}

	private List<MovieRecord> Query(string filter, object value)
	{
		using var command = _connection.CreateCommand();
		command.CommandText = "SELECT path, position, duration, last_played, preferences FROM movies " + filter;
		command.Parameters.AddWithValue("$value", value);
		using var reader = command.ExecuteReader();
		var movies = new List<MovieRecord>();
		while (reader.Read())
		{
			movies.Add(new MovieRecord(reader.GetString(0), TimeSpan.FromMilliseconds(reader.GetInt64(1)), TimeSpan.FromMilliseconds(reader.GetInt64(2)),
				DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)), AppSettings.DeserializePreferences(reader.GetString(4))));
		}
		return movies;
	}

	public void Dispose() => _connection.Dispose();
}
