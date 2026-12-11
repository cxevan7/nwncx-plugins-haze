string result = CX.Plugins.Wake.Checks.Run();
Console.WriteLine(result);
return result.StartsWith("wakecheck: passed", StringComparison.Ordinal) ? 0 : 1;
