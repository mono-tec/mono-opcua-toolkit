using MonoTec.OpcUa.Client;

var secure = new OpcUaConnectionOptions { EndpointUrl = "opc.tcp://server.example:4840/test" };
var local = secure with { EndpointUrl = "opc.tcp://127.0.0.1:4840", AllowUnencryptedLoopback = true };
var ipv6 = local with { EndpointUrl = "opc.tcp://[::1]:4840" };

if (secure.Validate().AbsolutePath != "/test" || !local.Validate().IsLoopback || !ipv6.Validate().IsLoopback)
{
    throw new InvalidOperationException("Valid OPC UA endpoints must keep their path and address.");
}

var invalid = new[]
{
    secure with { AllowUnencryptedLoopback = true },
    secure with { EndpointUrl = "https://localhost:4840" },
    secure with { EndpointUrl = "opc.tcp://localhost" },
    secure with { EndpointUrl = "opc.tcp://localhost:0" },
    secure with { EndpointUrl = "opc.tcp://user:dummy@localhost:4840" },
    secure with { EndpointUrl = "opc.tcp://localhost:4840?query" },
    secure with { EndpointUrl = "opc.tcp://localhost:4840#fragment" },
    secure with { TimeoutSeconds = 0 },
    secure with { TimeoutSeconds = 301 }
};

foreach (OpcUaConnectionOptions options in invalid)
{
    try
    {
        options.Validate();
    }
    catch (ArgumentException)
    {
        continue;
    }

    throw new InvalidOperationException("Invalid OPC UA connection options were accepted.");
}

Console.WriteLine($"Passed {invalid.Length + 3} connection option checks.");
