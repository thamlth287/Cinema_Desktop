using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;

namespace CinemaPOS.Launcher
{
    internal class Program
    {
        [STAThread]
        static async Task Main()
        {
            string? root = FindSolutionRoot();

            if (root == null)
            {
                MessageBox.Show("Không tìm thấy thư mục CinemaPOS!");
                return;
            }

            string apiProject = Path.Combine(
                root, "CinemaPOS.Api", "CinemaPOS.Api.csproj");

            string customerProject = Path.Combine(
                root, "CinemaPOS.Customer",
                "CinemaPOS.Customer.csproj");

            Process? api = null;
            Process? customer = null;

            try
            {
                if (!await IsApiReady())
                {
                    api = StartDotnet(
                        root, "run",
                        "--project", apiProject
                    );

                    bool ready = false;

                    for (int i = 0; i < 60; i++)
                    {
                        if (api.HasExited)
                            throw new Exception(
                                "Backend bị lỗi khi khởi động.");

                        if (await IsApiReady())
                        {
                            ready = true;
                            break;
                        }

                        await Task.Delay(1000);
                    }

                    if (!ready)
                        throw new Exception(
                            "Backend không phản hồi sau 60 giây.");
                }

                customer = StartDotnet(
                    root,
                    "run",
                    "--project", customerProject,
                    "--no-build"
                );

                await customer.WaitForExitAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    "CinemaPOS Launcher",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error
                );
            }
            finally
            {
                if (api != null)
                {
                    if (!api.HasExited)
                        api.Kill(entireProcessTree: true);

                    api.Dispose();
                }

                customer?.Dispose();
            }
        }

        static Process StartDotnet(
            string workingDirectory,
            params string[] args)
        {
            var info = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (string arg in args)
            {
                info.ArgumentList.Add(arg);
            }

            return Process.Start(info)
                ?? throw new Exception(
                    "Không thể khởi động dotnet.");
        }

        static async Task<bool> IsApiReady()
        {
            try
            {
                using var client = new HttpClient
                {
                    Timeout = TimeSpan.FromSeconds(2)
                };

                using var response = await client.GetAsync(
                    "http://localhost:5298/khach/api/app/phien"
                );

                return true;
            }
            catch
            {
                return false;
            }
        }

        static string? FindSolutionRoot()
        {
            DirectoryInfo? dir =
                new DirectoryInfo(AppContext.BaseDirectory);

            while (dir != null)
            {
                if (
                    File.Exists(Path.Combine(
                        dir.FullName, "CinemaPOS.slnx"))
                    &&
                    Directory.Exists(Path.Combine(
                        dir.FullName, "CinemaPOS.Api"))
                    &&
                    Directory.Exists(Path.Combine(
                        dir.FullName, "CinemaPOS.Customer"))
                )
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            return null;
        }
    }
}