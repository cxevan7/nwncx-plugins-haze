string result = CX.Plugins.Snow.Checks.Run();
Console.WriteLine(result);
return result.StartsWith("snowcheck: passed", StringComparison.Ordinal) ? 0 : 1;
