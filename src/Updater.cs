using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace MSServerMonitor
{
    public class ReleaseCheckResult
    {
        public bool Success { get; set; }
        public bool UpdateAvailable { get; set; }
        public string LatestVersion { get; set; }
        public string ReleaseNotes { get; set; }
        public string ReleaseUrl { get; set; }
        public string SetupDownloadUrl { get; set; }
        public string PortableDownloadUrl { get; set; }
        public string Error { get; set; }
    }

    public static class AppUpdater
    {
        public static ReleaseCheckResult CheckLatest()
        {
            ReleaseCheckResult res = new ReleaseCheckResult();
            try
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                }
                catch { }

                string apiUrl = string.Format("https://api.github.com/repos/{0}/releases/latest", AppInfo.RepoSlug);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.UserAgent = "MSServerMonitor/" + AppInfo.Version;
                req.Accept = "application/vnd.github+json";

                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                {
                    json = sr.ReadToEnd();
                }

                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> root = js.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null)
                {
                    res.Error = "Invalid GitHub response";
                    return res;
                }

                string tag = root.ContainsKey("tag_name") && root["tag_name"] != null ? root["tag_name"].ToString() : "";
                string verStr = tag.TrimStart('v', 'V').Trim();
                res.LatestVersion = verStr;
                res.ReleaseNotes = root.ContainsKey("body") && root["body"] != null ? root["body"].ToString() : "";
                res.ReleaseUrl = root.ContainsKey("html_url") && root["html_url"] != null ? root["html_url"].ToString() : "";

                object[] assets = root.ContainsKey("assets") ? root["assets"] as object[] : null;
                if (assets != null)
                {
                    foreach (object ao in assets)
                    {
                        Dictionary<string, object> ad = ao as Dictionary<string, object>;
                        if (ad == null) continue;
                        string name = ad.ContainsKey("name") && ad["name"] != null ? ad["name"].ToString() : "";
                        string dl = ad.ContainsKey("browser_download_url") && ad["browser_download_url"] != null ? ad["browser_download_url"].ToString() : "";
                        if (string.Equals(name, "MSServerMonitor-Setup.exe", StringComparison.OrdinalIgnoreCase))
                            res.SetupDownloadUrl = dl;
                        else if (string.Equals(name, "MSServerMonitor.exe", StringComparison.OrdinalIgnoreCase))
                            res.PortableDownloadUrl = dl;
                    }
                }

                Version remoteV;
                Version localV;
                if (Version.TryParse(verStr, out remoteV) && Version.TryParse(AppInfo.Version, out localV))
                {
                    res.UpdateAvailable = (remoteV > localV);
                }
                res.Success = true;
            }
            catch (Exception ex)
            {
                res.Error = ex.Message;
            }
            return res;
        }

        public static void RunInteractiveUpdate(Form owner, ReleaseCheckResult knownResult, bool portableMode)
        {
            ReleaseCheckResult rel = knownResult;
            if (rel == null || !rel.Success)
            {
                owner.Cursor = Cursors.WaitCursor;
                rel = CheckLatest();
                owner.Cursor = Cursors.Default;
            }

            if (!rel.Success)
            {
                MessageBox.Show(owner, "Could not check for updates:\n" + rel.Error,
                    "Check for Updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!rel.UpdateAvailable)
            {
                MessageBox.Show(owner,
                    string.Format("MS Server Monitor is up to date (v{0}).", AppInfo.Version),
                    "No Updates Available", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string dlUrl = portableMode ? rel.PortableDownloadUrl : rel.SetupDownloadUrl;
            if (string.IsNullOrEmpty(dlUrl)) dlUrl = rel.SetupDownloadUrl ?? rel.PortableDownloadUrl;
            if (string.IsNullOrEmpty(dlUrl))
            {
                MessageBox.Show(owner,
                    string.Format("Update v{0} found, but no downloadable installer asset was attached.\nOpening release page.", rel.LatestVersion),
                    "Update Available", MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (!string.IsNullOrEmpty(rel.ReleaseUrl)) Process.Start(rel.ReleaseUrl);
                return;
            }

            string notes = string.IsNullOrEmpty(rel.ReleaseNotes) ? "" : ("\n\nRelease Notes:\n" + rel.ReleaseNotes);
            DialogResult dr = MessageBox.Show(owner,
                string.Format("A new version is available!\n\nCurrent: v{0}\nLatest:  v{1}{2}\n\nDownload and install now?",
                    AppInfo.Version, rel.LatestVersion, notes),
                "MS Server Monitor Update",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (dr != DialogResult.Yes) return;

            using (UpdateProgressDialog dlg = new UpdateProgressDialog(dlUrl, rel.LatestVersion, portableMode))
            {
                dlg.ShowDialog(owner);
            }
        }
    }

    internal class UpdateProgressDialog : Form
    {
        private ProgressBar _pb;
        private Label _lbl;
        private string _url;
        private string _ver;
        private bool _portable;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            WindowChromeHelper.ApplyDwmChrome(this);
            WindowChromeHelper.UpdateRoundedRegion(this, 14);
        }

        public UpdateProgressDialog(string url, string version, bool portable)
        {
            _url = url;
            _ver = version;
            _portable = portable;

            this.Text = "Updating MS Server Monitor";
            this.FormBorderStyle = FormBorderStyle.None;
            Ui.FitDialogToScreen(this, 440, 152);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Theme.Canvas;
            this.ForeColor = Theme.TextPrimary;
            this.Font = Ui.Reg(9.5f);
            this.Controls.Add(DialogChrome.CreateHeader(this, "Updating MS Server Monitor"));

            _lbl = new Label();
            _lbl.UseMnemonic = false;
            _lbl.Text = string.Format("Downloading v{0}...", _ver);
            _lbl.SetBounds(Ui.S(18), Ui.S(56), this.Width - Ui.S(36), Ui.S(22));
            _lbl.ForeColor = Theme.TextPrimary;

            _pb = new ProgressBar();
            _pb.SetBounds(Ui.S(18), Ui.S(88), this.Width - Ui.S(36), Ui.S(22));
            _pb.Minimum = 0;
            _pb.Maximum = 100;

            this.Controls.Add(_lbl);
            this.Controls.Add(_pb);
            this.Shown += OnShownStart;
        }

        private void OnShownStart(object sender, EventArgs e)
        {
            Thread t = new Thread(delegate()
            {
                try
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                    }
                    catch { }

                    string fileName = _portable
                        ? string.Format("MSServerMonitor-v{0}.exe", _ver)
                        : string.Format("MSServerMonitor-Setup-v{0}.exe", _ver);
                    string targetPath = Path.Combine(Path.GetTempPath(), fileName);

                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "MSServerMonitor/" + AppInfo.Version);
                        wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs ev)
                        {
                            try
                            {
                                this.BeginInvoke((MethodInvoker)delegate
                                {
                                    _pb.Value = Math.Max(0, Math.Min(100, ev.ProgressPercentage));
                                    _lbl.Text = string.Format("Downloading v{0}... {1}% ({2} KB)",
                                        _ver, ev.ProgressPercentage, ev.BytesReceived / 1024);
                                });
                            }
                            catch { }
                        };
                        wc.DownloadFileCompleted += delegate(object s, System.ComponentModel.AsyncCompletedEventArgs ev)
                        {
                            if (ev.Error != null)
                            {
                                this.BeginInvoke((MethodInvoker)delegate
                                {
                                    MessageBox.Show(this, "Download failed:\n" + ev.Error.Message, "Update Error",
                                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                                    this.Close();
                                });
                                return;
                            }

                            this.BeginInvoke((MethodInvoker)delegate
                            {
                                LaunchDownloadedUpdate(targetPath);
                            });
                        };
                        wc.DownloadFileAsync(new Uri(_url), targetPath);
                    }
                }
                catch (Exception ex)
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        MessageBox.Show(this, "Update failed:\n" + ex.Message, "Update Error",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        this.Close();
                    });
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void LaunchDownloadedUpdate(string downloadedFile)
        {
            try
            {
                if (!File.Exists(downloadedFile) || new FileInfo(downloadedFile).Length < 50000)
                {
                    throw new Exception("Downloaded file is incomplete.");
                }

                if (_portable && _url.EndsWith("MSServerMonitor.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string curExe = Application.ExecutablePath;
                    string args = string.Format("/c ping 127.0.0.1 -n 3 >nul & move /y \"{0}\" \"{1}\" & start \"\" \"{1}\"",
                        downloadedFile, curExe);
                    ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", args);
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                }
                else
                {
                    ProcessStartInfo psi = new ProcessStartInfo(downloadedFile, "/S /RELAUNCH");
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
                Application.Exit();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not launch updater:\n" + ex.Message, "Update Error",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                this.Close();
            }
        }
    }
}
