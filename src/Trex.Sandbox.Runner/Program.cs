using Trex.Application.Sandbox;

if (args.Length >= 1 && string.Equals(args[0], "tools", StringComparison.Ordinal))
{
    return RunTools(args);
}

Console.WriteLine("TREX sandbox runner baseline. No assessment behavior is implemented.");
return 0;

static int RunTools(string[] arguments)
{
    if (arguments.Length >= 2
        && string.Equals(arguments[1], "validate", StringComparison.Ordinal))
    {
        string? catalog = null;
        for (var index = 2; index < arguments.Length; index++)
        {
            if (string.Equals(arguments[index], "--catalog", StringComparison.Ordinal)
                && index + 1 < arguments.Length)
            {
                catalog = arguments[index + 1];
                index++;
            }
            else if (catalog is null && !arguments[index].StartsWith("--", StringComparison.Ordinal))
            {
                catalog = arguments[index];
            }
        }

        if (string.IsNullOrWhiteSpace(catalog))
        {
            Console.Error.WriteLine("Usage: tools validate --catalog <path>");
            return 2;
        }

        var result = ToolCatalogValidator.Validate(catalog);
        if (result.IsValid)
        {
            Console.WriteLine($"Tool catalog '{catalog}' is valid.");
            return 0;
        }

        foreach (var error in result.Errors)
        {
            Console.Error.WriteLine(error);
        }

        return 1;
    }

    Console.Error.WriteLine("Usage: tools validate --catalog <path>");
    return 2;
}