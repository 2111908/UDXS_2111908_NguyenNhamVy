using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;
using HtmlAgilityPack;
using Newtonsoft.Json.Linq;
using System.IO;
using System.Text;
using System.Linq;
using System.Drawing;

namespace UDXS_2111908_NguyenNhamVy
{
    public partial class Form1 : Form
    {

        private HttpClient _http;

        public Form1()
        {
            InitializeComponent();
            InitControls();
            _http = new HttpClient();
            _http.Timeout = TimeSpan.FromSeconds(60); // hoặc 30
            _http.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
            InitControls();
        }

        private void InitControls()
        {
            // Xoá cột cũ (nếu có)
            dgvResults.Columns.Clear();

            // Tạo cột "Giải"
            var colPrize = new DataGridViewTextBoxColumn
            {
                Name = "colPrize",
                HeaderText = "Giải",
                DataPropertyName = "Prize", // nếu bạn bind object
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };

            // Tạo cột "Số"
            var colNumber = new DataGridViewTextBoxColumn
            {
                Name = "colNumber",
                HeaderText = "Số",
                DataPropertyName = "Number", // nếu bạn bind object
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter },
                SortMode = DataGridViewColumnSortMode.NotSortable
            };

            dgvResults.Columns.AddRange(colPrize, colNumber);

            // Các cấu hình chung
            dgvResults.AllowUserToAddRows = false;
            dgvResults.AllowUserToDeleteRows = false;
            dgvResults.ReadOnly = true;
            dgvResults.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvResults.MultiSelect = false;
            dgvResults.RowHeadersVisible = false;

            // ComboBox items (nếu bạn chưa thêm trong Designer)
            if (cbRegion.Items.Count == 0)
            {
                cbRegion.Items.AddRange(new[] { "Miền Bắc", "Miền Trung", "Miền Nam" });
                cbRegion.SelectedIndex = 0;
            }

            // Ensure DataGridView has expected columns
            if (dgvResults.Columns.Count == 0)
            {
                dgvResults.Columns.Add("colPrize", "Giải");
                dgvResults.Columns.Add("colNumber", "Số");
                dgvResults.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            }

            dtpDate.Value = DateTime.Today;
            btnFetch.Click += async (s, e) => await FetchResultsAsync();
            btnSaveCsv.Click += (s, e) => SaveCsv();
            timerAuto.Tick += async (s, e) => await FetchResultsAsync();
            // set notify icon (use a default icon)
            notifyIcon.Icon = SystemIcons.Application;
            notifyIcon.Visible = true;
        }

        #region Fetch & Parse
        private string BuildUrlForRegion(string region, DateTime date)
{
    switch (region)
    {
        case "Miền Bắc":
            return "https://xskt.com.vn/rss-feed/mien-bac-xsmb.rss";
        case "Miền Trung":
            return "https://xskt.com.vn/rss-feed/mien-trung-xsmt.rss";
        case "Miền Nam":
            return "https://xskt.com.vn/rss-feed/mien-nam-xsmn.rss";
        default:
            return "https://xskt.com.vn/rss-feed/mien-bac-xsmb.rss";
    }
}
        private async Task FetchResultsAsync()
        {
            try
            {
                SetStatus("Đang tải...");
                btnFetch.Enabled = false;
                dgvResults.Rows.Clear();
                string url = BuildUrlForRegion(cbRegion.SelectedItem.ToString(), dtpDate.Value);

                // HTTP request
                var resp = await _http.GetAsync(url);
                resp.EnsureSuccessStatusCode();
                string body = await resp.Content.ReadAsStringAsync();

                // Show raw for debugging
                txtRaw.Text = body;

                // Try parse JSON -> if fail parse HTML
                var rows = new List<PrizeRow>();
                if (!TryParseJson(body, out rows))
                {
                    rows = ParseHtml(body);
                }

                if (rows.Count == 0)
                {
                    // fallback: try regex scan for 3-6 digit numbers with keywords
                    rows = FallbackRegexExtract(body);
                }

                foreach (var r in rows)
                {
                    dgvResults.Rows.Add(r.Prize, r.Number);
                }

                SetStatus($"Hoàn tất — {rows.Count} dòng.");
                if (rows.Count > 0)
                {
                    notifyIcon.ShowBalloonTip(3000, "Xổ số", "Đã có kết quả mới.", ToolTipIcon.Info);
                }
            }
            catch (Exception ex)
            {
                SetStatus("Lỗi: " + ex.Message);
            }
            finally
            {
                btnFetch.Enabled = true;
            }
        }

        private void SetStatus(string text)
        {
            lblStatus.Text = text;
            Application.DoEvents();
        }
        #endregion

        #region Parsers


        private class PrizeRow { public string Prize { get; set; } public string Number { get; set; } }

        private bool TryParseJson(string body, out List<PrizeRow> rows)
        {
            rows = new List<PrizeRow>();
            body = body?.Trim() ?? "";
            if (string.IsNullOrEmpty(body) || !(body.StartsWith("{") || body.StartsWith("["))) return false;

            try
            {
                var token = JToken.Parse(body);

                // Thử các key phổ biến: "results", "data", "items"
                JToken results = token["results"] ?? token["data"] ?? token["items"] ?? null;

                // Nếu top-level là array of objects
                if (results == null && token.Type == JTokenType.Array) results = token;

                if (results != null && results.Type == JTokenType.Array)
                {
                    foreach (var it in results)
                    {
                        // cố gắng detect các key phổ biến
                        string prize = (string)(it["prize"] ?? it["name"] ?? it["grade"] ?? it["gia"]);
                        string number = (string)(it["number"] ?? it["num"] ?? it["value"] ?? it["so"]);
                        if (string.IsNullOrEmpty(number))
                        {
                            // có thể object có nhiều số trong mảng
                            var arr = it["numbers"] ?? it["nums"];
                            if (arr != null && arr.Type == JTokenType.Array)
                            {
                                number = string.Join(", ", arr.Select(x => x.ToString()));
                            }
                        }
                        if (string.IsNullOrEmpty(prize) && !string.IsNullOrEmpty(number))
                            prize = "(Không tên)";

                        if (!string.IsNullOrEmpty(number))
                            rows.Add(new PrizeRow { Prize = prize ?? "(không tên)", Number = number.Trim() });
                    }
                    return rows.Count > 0;
                }
            }
            catch
            {
                // parse fail
            }
            rows = new List<PrizeRow>();
            return false;
        }

        private List<PrizeRow> ParseHtml(string html)
        {
            var list = new List<PrizeRow>();
            var doc = new HtmlAgilityPack.HtmlDocument();
            doc.LoadHtml(html);

            // Lấy các dòng kết quả trong bảng chính
            var rows = doc.DocumentNode.SelectNodes("//table[contains(@class,'table') and contains(@class,'result')]/tbody/tr");
            if (rows != null)
            {
                foreach (var tr in rows)
                {
                    var cells = tr.SelectNodes("./td");
                    if (cells != null && cells.Count >= 2)
                    {
                        string prize = cells[0].InnerText.Trim();
                        string numbers = cells[1].InnerText
                            .Replace("\n", " ")
                            .Replace("\r", " ")
                            .Trim();

                        if (!string.IsNullOrEmpty(numbers))
                        {
                            list.Add(new PrizeRow { Prize = prize, Number = numbers });
                        }
                    }
                }
            }

            return list;
        }


        private List<PrizeRow> FallbackRegexExtract(string text)
        {
            var list = new List<PrizeRow>();
            var matches = System.Text.RegularExpressions.Regex.Matches(text, @"(Giai|Giải|DB|ĐB|GIAI|GIẢI|GIA|GIẢI)\s*[:\-]?\s*([^\n\r<]+)\s+(\d{2,6})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (System.Text.RegularExpressions.Match m in matches)
            {
                string prize = m.Groups[1].Value + " " + m.Groups[2].Value;
                string number = m.Groups[3].Value;
                list.Add(new PrizeRow { Prize = prize.Trim(), Number = number.Trim() });
            }
            // Nếu vẫn rỗng, tìm các dãy số 5-6 chữ số trong toàn văn và đánh tag theo thứ tự (kém chính xác)
            if (list.Count == 0)
            {
                var m2 = System.Text.RegularExpressions.Regex.Matches(text, @"\b\d{5,6}\b");
                int i = 1;
                foreach (System.Text.RegularExpressions.Match m in m2)
                {
                    list.Add(new PrizeRow { Prize = "Số " + i, Number = m.Value });
                    i++;
                }
            }
            return list;
        }
        #endregion

        #region Save CSV
        private void SaveCsv()
        {
            if (dgvResults.Rows.Count == 0)
            {
                MessageBox.Show("Không có dữ liệu để lưu.");
                return;
            }
            using (var sfd = new SaveFileDialog())
            {
                sfd.Filter = "CSV file|*.csv";
                sfd.FileName = $"xo-so-{cbRegion.SelectedItem}-{dtpDate.Value:yyyyMMdd}.csv";
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("Giai,So");
                    foreach (DataGridViewRow r in dgvResults.Rows)
                    {
                        if (r.IsNewRow) continue;
                        string prize = r.Cells[0].Value?.ToString().Replace(",", " ") ?? "";
                        string num = r.Cells[1].Value?.ToString().Replace(",", " ") ?? "";
                        sb.AppendLine($"{prize},{num}");
                    }
                    File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
                    MessageBox.Show("Đã lưu: " + sfd.FileName);
                }
            }
        }
        #endregion

        #region Auto-refresh control (optional)
        // gọi để bật/tắt auto: timerAuto.Interval = minutes*60000; timerAuto.Start()/Stop();
        #endregion
    }
    
}
