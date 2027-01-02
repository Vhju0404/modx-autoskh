using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace ModX.AutoSkh.Core
{
    public static class TelegramClient
    {
        public static void SendAsync(string token, string chatId, string message)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId) || string.IsNullOrWhiteSpace(message))
                return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err;
                TrySend(token, chatId, message, out err);
            });
        }

        public static bool TrySend(string token, string chatId, string message, out string error)
        {
            error = "";
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId))
            {
                error = "Thiếu Bot Token hoặc Chat ID";
                return false;
            }
            try
            {
                CaptchaClient.ConfigureTlsForWin2012();
                string url = "https://api.telegram.org/bot" + token.Trim() + "/sendMessage";
                string body = "chat_id=" + Uri.EscapeDataString(chatId.Trim()) + "&text=" + Uri.EscapeDataString(message);
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.Timeout = 10000;
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                using (var rs = req.GetRequestStream()) rs.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    return (int)resp.StatusCode >= 200 && (int)resp.StatusCode < 300;
                }
            }
            catch (WebException wex)
            {
                var resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        error = "HTTP " + (int)resp.StatusCode + ": " + sr.ReadToEnd();
                }
                else error = wex.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
