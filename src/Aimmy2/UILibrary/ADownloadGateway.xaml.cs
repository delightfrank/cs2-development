using Other;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;

namespace Aimmy2.UILibrary
{
    /// <summary>
    /// Interaction logic for ADownloadGateway.xaml
    /// </summary>
    public partial class ADownloadGateway : UserControl
    {
        private static readonly HttpClient httpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

        static ADownloadGateway()
        {
            httpClient.DefaultRequestHeaders.Add("User-Agent", "Aimmy2");
            httpClient.DefaultRequestHeaders.Add("Accept", "application/vnd.github.v3+json");
        }

        public ADownloadGateway(string Name, string Path)
        {
            InitializeComponent();
            Title.Content = Name;

            DownloadButton.Click += async (s, e) =>
            {
                if ((string)DownloadButton.Content == "\xE895") return;

                DownloadButton.Content = "\xE895";

                var encodedName = Uri.EscapeDataString(Name);
                var downloadUri = new Uri($"https://github.com/BabyHamsta/Aimmy/raw/Aimmy-V2/{Path}/{encodedName}");
                var downloadResult = await DownloadFileAsync(downloadUri, Path, Name);

                if (downloadResult)
                {
                    LogManager.Log(LogManager.LogLevel.Info, $"已下载 {Name} 到 bin/{Path}/{Name}", true);
                    RemoveFromParent();
                }
                else
                {
                    DownloadButton.Content = "\xE896"; // Consider resetting this in both cases for consistency
                }
            };
        }

        private static async Task<bool> DownloadFileAsync(Uri uri, string path, string name)
        {
            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                LogManager.Log(LogManager.LogLevel.Error, $"拒绝非 HTTPS 下载请求: {uri}", true);
                return false;
            }

            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name || name.Contains("..") || path.Contains(".."))
            {
                LogManager.Log(LogManager.LogLevel.Error, $"非法下载路径或文件名: {path}/{name}", true);
                return false;
            }

            string binRoot = Path.GetFullPath("bin");
            string fullPath = Path.GetFullPath(Path.Combine(binRoot, path, name));
            if (!fullPath.StartsWith(binRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                LogManager.Log(LogManager.LogLevel.Error, $"路径越界被拦截: {fullPath}", true);
                return false;
            }

            string tmpPath = fullPath + ".tmp";
            try
            {
                using var response = await httpClient.GetAsync(uri);
                if (!response.IsSuccessStatusCode)
                {
                    LogManager.Log(LogManager.LogLevel.Error, $"下载 {name} 失败（{uri}）。状态: {response.StatusCode} - {response.ReasonPhrase}", true);
                    return false;
                }

                var content = await response.Content.ReadAsByteArrayAsync();
                var dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                await File.WriteAllBytesAsync(tmpPath, content);
                File.Move(tmpPath, fullPath, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                LogManager.Log(LogManager.LogLevel.Error, $"下载 {name} 异常: {ex.Message}", true);
                return false;
            }
        }

        private void RemoveFromParent() // lol
        {
            if (Parent is StackPanel stackPanel)
            {
                Application.Current.Dispatcher.Invoke(() => stackPanel.Children.Remove(this));
            }
        }
    }
}