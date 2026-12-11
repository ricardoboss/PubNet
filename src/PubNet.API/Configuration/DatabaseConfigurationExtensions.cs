using Microsoft.Extensions.Configuration.EnvironmentVariables;

namespace PubNet.API.Configuration;

public static class DatabaseConfigurationExtensions
{
	extension(IConfigurationBuilder builder)
	{
		public IConfigurationBuilder AddDatabaseConfiguration(SettingsRegistry registry, string? connectionString,
			ILoggerFactory loggerFactory)
		{
			if (string.IsNullOrWhiteSpace(connectionString))
			{
				loggerFactory.CreateLogger<DatabaseConfigurationProvider>().LogWarning(
					"No 'PubNet' connection string configured; instance settings will not be read from the database");

				return builder;
			}

			var source = new DatabaseConfigurationSource(registry, connectionString, loggerFactory);
			// Appsettings supply defaults; deployment environment and command-line values win.
			for (var index = 0; index < builder.Sources.Count; index++)
			{
				if (builder.Sources[index] is not EnvironmentVariablesConfigurationSource { Prefix: null or "" })
					continue;

				builder.Sources.Insert(index, source);
				return builder;
			}

			return builder.Add(source);
		}
	}
}
