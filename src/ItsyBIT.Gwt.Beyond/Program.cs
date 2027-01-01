using ItsyBIT.Gwt.Beyond;

// colours in a terminal, unless somebody asked for none (no-color.org)
var colours = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));
return Cli.Run(args, Console.Out, Console.Error, colours && !Console.IsOutputRedirected, colours && !Console.IsErrorRedirected);
