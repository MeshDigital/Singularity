using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Singularity.Configuration;
using Xunit;

namespace Singularity.Tests.Services;

public class ConfigManagerSaveTests
{
    [Fact]
    public async Task ManySavesAtOnce_AllEnd_AndLeaveAWholeFile()
    {
        var folder = Directory.CreateTempSubdirectory("singularity-config-").FullName;
        try
        {
            var path = Path.Combine(folder, "config.ini");
            var manager = new ConfigManager(path);

            await Task.WhenAll(Enumerable.Range(1, 30).Select(i => Task.Run(() =>
                manager.Save(new AppConfig { ListenPort = 40000 + i, EnableNetworkActivityMonitor = true }))));

            var saved = new ConfigManager(path).Load();
            Assert.InRange(saved.ListenPort, 40001, 40030);
            Assert.True(saved.EnableNetworkActivityMonitor); // the last line of the file
            Assert.Equal(new[] { path }, Directory.GetFiles(folder)); // no temporary file left
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
