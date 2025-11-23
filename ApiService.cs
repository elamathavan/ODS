using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json.Linq;
using System.Configuration;

namespace FltPTMBTM
{
    public static class ApiService
    {
        private static readonly string TokenUrl = ConfigurationManager.AppSettings["TokenUrl"];
        private static readonly string ManifestUrl = ConfigurationManager.AppSettings["ApiBaseUrl"] + "/manifest";
        private static readonly string ManifestLegUrl = ConfigurationManager.AppSettings["ApiBaseUrl"] + "/manifest/";
        private static readonly string UserKey = ConfigurationManager.AppSettings["ApiUserKey"];

        // Generate token (synchronous wrapper)
        public static string GenerateToken()
        {
            using (var client = new HttpClient())
            {
                client.DefaultRequestHeaders.Clear();
                client.DefaultRequestHeaders.Add("user_key", UserKey);

                var body = new
                {
                    credentials = new
                    {
                        username = ConfigurationManager.AppSettings["ApiUsername"],
                        password = ConfigurationManager.AppSettings["ApiPassword"],
                        domain = ConfigurationManager.AppSettings["ApiDomain"],
                        ChannelType = ConfigurationManager.AppSettings["ApiChannelType"]
                    }
                };

                var jsonBody = Newtonsoft.Json.JsonConvert.SerializeObject(body);
                var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                var resp = client.PostAsync(TokenUrl, content).Result;
                if (!resp.IsSuccessStatusCode) throw new Exception($"Token API failed: {resp.StatusCode} {resp.ReasonPhrase}");

                var respJson = resp.Content.ReadAsStringAsync().Result;
                var j = JObject.Parse(respJson);

                // token field location may vary — check actual response. Try common paths.
                var token = (string) j["token"] ?? (string) j["data"]?["token"] ?? (string) j["accessToken"] ?? (string) j["data"]?["accessToken"];
                return token;
            }
        }

        // Call manifest search (POST as per earlier example). Returns JObject root
        public static JObject CallManifestSearch(string origin, string destination, string carrierCode, DateTime beginDate, string identifier, int flightType, string token)
        {
            using (var client = new HttpClient())
            {
                client.DefaultRequestHeaders.Clear();
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                client.DefaultRequestHeaders.Add("user_key", UserKey);

                // The manifest API may be POST or GET depending on your swagger; example uses POST body
                var payload = new
                {
                    Origin = origin,
                    Destination = destination,
                    CarrierCode = carrierCode,
                    BeginDate = beginDate.ToString("yyyy-MM-ddTHH:mm:ss"),
                    Identifier = identifier,
                    FlightType = flightType
                };

                var jsonBody = Newtonsoft.Json.JsonConvert.SerializeObject(payload);
                var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                var resp = client.PostAsync(ManifestUrl, content).Result;
                if (!resp.IsSuccessStatusCode) throw new Exception($"Manifest search failed: {resp.StatusCode} {resp.ReasonPhrase}");
                var respJson = resp.Content.ReadAsStringAsync().Result;
                return JObject.Parse(respJson);
            }
        }

        // Get manifest detail using legKey (GET)
        public static JObject CallManifestByLegKey(string legKey, string token)
        {
            using (var client = new HttpClient())
            {
                client.DefaultRequestHeaders.Clear();
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                client.DefaultRequestHeaders.Add("user_key", UserKey);

                var url = ManifestLegUrl + Uri.EscapeDataString(legKey);
                var resp = client.GetAsync(url).Result;
                if (!resp.IsSuccessStatusCode) throw new Exception($"Manifest detail failed: {resp.StatusCode} {resp.ReasonPhrase}");
                var respJson = resp.Content.ReadAsStringAsync().Result;
                return JObject.Parse(respJson);
            }
        }
    }
}
