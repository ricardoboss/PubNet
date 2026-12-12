using CliWrap;
using CliWrap.Buffered;

namespace PubNet.Worker.Services;

public class DartCli(ILogger<DartCli> logger)
{
	private string? _dartBinary;

	private async Task<string> FindDartBinaryAsync(CancellationToken cancellationToken)
	{
		if (_dartBinary is not null)
			return _dartBinary;

		var (lookup, binary) = OperatingSystem.IsWindows() ? ("where.exe", "dart.bat")
			: OperatingSystem.IsLinux() || OperatingSystem.IsMacOS() ? ("which", "dart")
			: throw new NotSupportedException("Your platform is not supported.");

		var result = await Cli.Wrap(lookup)
			.WithArguments([binary])
			.WithValidation(CommandResultValidation.None)
			.ExecuteBufferedAsync(cancellationToken);

		if (result.ExitCode != 0)
			throw new InvalidOperationException($"Unable to find {binary} ({result.StandardError})");

		if (result.StandardError.Length > 0)
			throw new InvalidOperationException(result.StandardError);

		using var output = new StringReader(result.StandardOutput);
		return _dartBinary = output.ReadLine() ?? throw new InvalidOperationException("Unable to determine binary path");
	}

	public Task<int> Format(string folder, string workingDir, CancellationToken cancellationToken = default)
		=> InvokeDart(["format", folder, "--set-exit-if-changed"], workingDir, cancellationToken);

	public Task<int> Doc(string workingDir, CancellationToken cancellationToken = default)
		=> InvokeDart(["doc"], workingDir, cancellationToken);

	public async Task<int> InvokeDart(string[] arguments, string workingDirectory,
		CancellationToken cancellationToken = default)
	{
		var command = Cli.Wrap(await FindDartBinaryAsync(cancellationToken))
			.WithArguments(arguments)
			.WithWorkingDirectory(workingDirectory)
			.WithValidation(CommandResultValidation.None)
			.WithStandardOutputPipe(PipeTarget.ToStream(Console.OpenStandardOutput()))
			.WithStandardErrorPipe(PipeTarget.ToStream(Console.OpenStandardError()));

		logger.LogTrace("Invoking dart binary with {Command} in {WorkingDirectory}", command.Arguments, workingDirectory);

		var result = await command.ExecuteAsync(cancellationToken);
		return result.ExitCode;
	}
}
