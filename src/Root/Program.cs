using Root;

var stdout = ConsoleText.StdOut();
var stderr = ConsoleText.StdErr();
try
{
    return Cli.Run(args, new CliContext
    {
        Paths = RootPaths.FromEnvironment(),
        Cwd = Environment.CurrentDirectory,
        Out = stdout,
        Err = stderr,
    });
}
finally
{
    stdout.Flush();
    stderr.Flush();
}
