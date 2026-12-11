using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using PubNet.API.Configuration;
using PubNet.API.DTO.Settings;
using PubNet.API.Services;

namespace PubNet.API.Tests;

public class SettingsServiceTests
{
	[Test]
	public async Task EnvironmentValue_OverridesDatabaseAndJson_AndCannotBeChanged()
	{
		var key = "PubNetSettingsTest" + Guid.NewGuid().ToString("N");
		var registry = new SettingsRegistryBuilder().With(new()
		{
			Key = key,
			Group = "Test",
			Label = "Test setting",
			Kind = SettingKind.Text,
		}).Build();
		using var env = new TestEnvironment(registry);
		await env.Settings.ApplyAsync(new Dictionary<string, string?> { [key] = "database" });

		Environment.SetEnvironmentVariable(key, "environment");
		try
		{
			var builder = new ConfigurationBuilder()
				.AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes($$"""{"{{key}}":"json"}""")))
				.AddEnvironmentVariables()
				.AddDatabaseConfiguration(registry, "Host=unused", NullLoggerFactory.Instance);

			// Replace only the reader to keep the production insertion order without opening PostgreSQL.
			var database = builder.Sources.Single(source => source is DatabaseConfigurationSource);
			builder.Sources[builder.Sources.IndexOf(database)] = new MemoryConfigurationSource
			{
				InitialData = new Dictionary<string, string?> { [key] = await env.GetSettingAsync(key) },
			};
			var configuration = builder.Build();
			var service = new SettingsService(env.Db, configuration, registry, NullLogger<SettingsService>.Instance);

			var setting = service.GetAll().Single(entry => entry.Key == key);
			Assert.That(setting.Value, Is.EqualTo("environment"));
			Assert.That(setting.IsReadOnly, Is.True);
			await Assert.ThrowsAsync<InvalidSettingValueException>(() => service.ApplyAsync(
				new Dictionary<string, string?> { [key] = "dashboard" }));
			Assert.That(await env.GetSettingAsync(key), Is.EqualTo("database"));
			Assert.That(configuration[key], Is.EqualTo("environment"));
		}
		finally
		{
			Environment.SetEnvironmentVariable(key, null);
		}
	}

	[Test]
	public async Task ApplyAsync_Throws_ForAnUndeclaredKey()
	{
		// the registry is what keeps deployment configuration (connection strings, JWT keys) out of reach
		using var env = new TestEnvironment();

		await Assert.ThrowsAsync<UnknownSettingException>(
			() => env.Settings.ApplyAsync(new Dictionary<string, string?> { ["Jwt:SecretKey"] = "pwned" }));
	}

	[Test]
	public async Task ApplyAsync_Throws_ForAValueNotMatchingItsKind()
	{
		using var env = new TestEnvironment();

		await Assert.ThrowsAsync<InvalidSettingValueException>(() => env.Settings.ApplyAsync(
			new Dictionary<string, string?> { [RegistrationOptions.OpenRegistrationKey] = "yes please" }));
	}

	[Test]
	public async Task ApplyAsync_Throws_ForARelativeUrl()
	{
		var registry = new SettingsRegistryBuilder().With(new()
		{
			Key = "Test:Url",
			Group = "Test",
			Label = "Url",
			Kind = SettingKind.Url,
		}).Build();

		using var env = new TestEnvironment(registry);

		await Assert.ThrowsAsync<InvalidSettingValueException>(() => env.Settings.ApplyAsync(
			new Dictionary<string, string?> { ["Test:Url"] = "/api/" }));
	}

	[Test]
	public async Task ApplyAsync_DoesNotPartiallyApply_AnInvalidChangeSet()
	{
		using var env = new TestEnvironment(new SettingsRegistryBuilder().WithTextSetting().Build());

		await Assert.ThrowsAsync<InvalidSettingValueException>(() => env.Settings.ApplyAsync(
			new Dictionary<string, string?>
			{
				[SettingsRegistryBuilder.TextKey] = "fine",
				[RegistrationOptions.OpenRegistrationKey] = "not a boolean",
			}));

		Assert.That(await env.GetSettingAsync(SettingsRegistryBuilder.TextKey), Is.Null);
	}

	[Test]
	public async Task ApplyAsync_RemovesTheOverride_ForANullValue()
	{
		using var env = new TestEnvironment();

		await env.Settings.ApplyAsync(
			new Dictionary<string, string?> { [RegistrationOptions.OpenRegistrationKey] = "true" });

		Assert.That(await env.GetSettingAsync(RegistrationOptions.OpenRegistrationKey), Is.EqualTo("true"));

		await env.Settings.ApplyAsync(
			new Dictionary<string, string?> { [RegistrationOptions.OpenRegistrationKey] = null });

		Assert.That(await env.Db.Settings.AnyAsync(s => s.Key == RegistrationOptions.OpenRegistrationKey),
			Is.False);
	}

	[Test]
	public async Task ApplyAsync_OverwritesAnExistingValue()
	{
		using var env = new TestEnvironment();

		await env.Settings.ApplyAsync(
			new Dictionary<string, string?> { [RegistrationOptions.OpenRegistrationKey] = "true" });
		await env.Settings.ApplyAsync(
			new Dictionary<string, string?> { [RegistrationOptions.OpenRegistrationKey] = "false" });

		Assert.That(await env.GetSettingAsync(RegistrationOptions.OpenRegistrationKey), Is.EqualTo("false"));
	}

	[Test]
	public async Task ApplyAsync_DoesNotTouchTheOnboardingMarker()
	{
		// the completion marker shares the table but is not a declared setting
		using var env = new TestEnvironment();

		await env.Onboarding.CompleteAsync(TestEnvironment.ValidRequest());

		await env.Settings.ApplyAsync(
			new Dictionary<string, string?> { [RegistrationOptions.OpenRegistrationKey] = "true" });

		Assert.That(await env.GetSettingAsync(OnboardingService.CompletedAtSettingKey), Is.Not.Null);
	}

	[Test]
	public void GetAll_NeverReturnsSecrets()
	{
		using var env = new TestEnvironment(new SettingsRegistryBuilder().WithSecretSetting().Build());

		env.Configuration[SettingsRegistryBuilder.SecretKey] = "hunter2";

		var secret = env.Settings.GetAll().Single(d => d.Key == SettingsRegistryBuilder.SecretKey);

		Assert.That(secret.Value, Is.Null);
	}

	[Test]
	public void GetAll_ReturnsTheEffectiveValue()
	{
		using var env = new TestEnvironment();

		env.Configuration[RegistrationOptions.OpenRegistrationKey] = "true";

		var setting = env.Settings.GetAll().Single(d => d.Key == RegistrationOptions.OpenRegistrationKey);

		Assert.That(setting.Value, Is.EqualTo("true"));
	}
}
