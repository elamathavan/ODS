using IndiGo.Zensar.Utility;
using System;
using System.Configuration;
using System.Data;
using System.Data.SqlClient;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace FltPTMBTM
{
    public static class DataLayer
    {
        static SqlConnection conn;
        static string ODSconnectionString = ConfigurationManager.ConnectionStrings["ODSCONNECTION"].ConnectionString;
        static string RM_LIVEConnectionString = ConfigurationManager.ConnectionStrings["RM_LIVEConnection"].ConnectionString;
        static LogHelper logHelper = new LogHelper();

        static DataLayer()
        {
            logHelper.LogInfo("Contrctor Start", "Step 1:" + DateTime.Now);
            conn = new SqlConnection(ODSconnectionString);
            logHelper.LogInfo("Contrctor End", "Step 2:" + DateTime.Now);
            if (conn.State == ConnectionState.Closed)
                conn.Open();

            logHelper.LogInfo("Contrctor End", "Step 3:" + DateTime.Now);
        }

        // ----------------------
        // This is the only method changed: it no longer calls the SP.
        // It calls Navitaire API(s) instead and builds dtFlightData with the same columns.
        // ----------------------
        public static void GetAndInsertPTMBTMData(DateTime dteFromdate, string CarrieerCode, string fltnbr, string OpSuffix, string Dep)
        {
            string CommandTimeOutValue = System.Configuration.ConfigurationManager.AppSettings["CommandTimeOut"];

            bool flag;
            try
            {
                // Build empty DataTable with SP's schema
                DataTable dtFlightData = BuildPTMBTMTable();

                // 1) Generate token
                string token = ApiService.GenerateToken();
                if (string.IsNullOrEmpty(token))
                {
                    logHelper.LogError("API Token", "Token generation failed.");
                    return;
                }

                // 2) Call manifest search API to get legKey(s)
                // Use dynamic parameters from function arguments (no hardcoding)
                JObject manifestRoot = ApiService.CallManifestSearch(
                    origin: Dep,
                    destination: "",                 // optional; empty if not available
                    carrierCode: CarrieerCode,
                    beginDate: dteFromdate,
                    identifier: fltnbr,
                    flightType: 0,
                    token: token
                );

                if (manifestRoot == null)
                {
                    logHelper.LogInfo("Manifest", "No manifest response");
                    return;
                }

                // extract legKeys (walk structure defensively)
                var legKeys = new List<string>();
                var dataArray = manifestRoot["data"];
                if (dataArray != null)
                {
                    foreach (var day in dataArray)
                    {
                        var journeys = day["journeys"];
                        if (journeys == null) continue;
                        foreach (var journey in journeys)
                        {
                            var segments = journey["segments"];
                            if (segments == null) continue;
                            foreach (var seg in segments)
                            {
                                var legs = seg["legs"];
                                if (legs == null) continue;
                                foreach (var leg in legs)
                                {
                                    var lk = (string)leg["legKey"];
                                    if (!string.IsNullOrEmpty(lk)) legKeys.Add(lk);
                                }
                            }
                        }
                    }
                }

                if (legKeys.Count == 0)
                {
                    logHelper.LogInfo("Manifest", $"No legKey found for {CarrieerCode} {fltnbr} {Dep} on {dteFromdate:yyyy-MM-dd}");
                    return;
                }

                // 3) For each legKey call manifest/{legKey} and map passengers to DataTable rows
                foreach (var legKey in legKeys)
                {
                    JObject detailRoot = ApiService.CallManifestByLegKey(legKey, token);
                    if (detailRoot == null) continue;

                    var detailData = detailRoot["data"];
                    if (detailData == null) continue;

                    var passengers = detailData["passengers"];
                    foreach (var pax in passengers ?? new JArray())
                    {
                        DataRow dr = dtFlightData.NewRow();

                        // Map fields — use passengerKey for PassengerID
                        dr["PNR"] = pax["recordLocator"]?.ToString() ?? DBNull.Value;
                        dr["PassengerID"] = pax["passengerKey"]?.ToString() ?? DBNull.Value;
                        dr["Title"] = pax["name"]?["title"]?.ToString() ?? DBNull.Value;
                        // combine first + last (if present)
                        var first = pax["name"]?["first"]?.ToString() ?? "";
                        var last = pax["name"]?["last"]?.ToString() ?? "";
                        dr["PAX NAME"] = string.IsNullOrWhiteSpace(first) && string.IsNullOrWhiteSpace(last) ? DBNull.Value : (first + (string.IsNullOrWhiteSpace(last) ? "" : " " + last));

                        dr["Infant"] = pax["infant"] != null ? (pax["infant"].Type == JTokenType.Boolean ? ((bool)pax["infant"] ? 1 : 0) : (int?)pax["infant"]) : DBNull.Value;

                        // flight header: use function params or manifest information where available
                        dr["DepartureStation"] = Dep ?? (pax["journey"]?["segment"]?["leg"]?["manifestLegKey"]?.ToString() ?? DBNull.Value);
                        // Hub station / Final destination: try to map from detail/inventory cross refs
                        dr["HUB STATION"] = detailData["inventoryLegCrossReferences"]?[0]?["marketInformation"]?["destination"]?.ToString() ?? DBNull.Value;

                        // Flight number — try to read from segment identifier if present, else use fltnbr parameter
                        var segIdentifier = pax["journey"]?["segment"]?["externalIdentifier"] ?? pax["journey"]?["segment"]?["identifier"];
                        dr["FlightNumber"] = segIdentifier?["identifier"]?.ToString() ?? fltnbr.Trim();

                        // Seat and sequence
                        dr["SEAT NO"] = pax["journey"]?["segment"]?["leg"]?["unitDesignator"]?.ToString() ?? DBNull.Value;
                        dr["SEQUENCE NO"] = pax["journey"]?["segment"]?["leg"]?["boardingSequence"]?.ToString() ?? DBNull.Value;

                        // STD: use leg designator departure if present, otherwise use input date
                        var stdStr = legKey != null ? (pax["journey"]?["segment"]?["leg"]?["priorityDate"]?.ToString() ?? null) : null;
                        DateTime stdDt;
                        if (!string.IsNullOrEmpty(stdStr) && DateTime.TryParse(stdStr, out stdDt))
                            dr["STD"] = stdDt;
                        else
                            dr["STD"] = dteFromdate;

                        // Connecting flight info (best-effort mapping)
                        dr["ConnectingFlight"] = detailData["inventoryLegCrossReferences"]?[0]?["marketInformation"]?["identifier"]?["identifier"]?.ToString() ?? DBNull.Value;
                        dr["Final Destination"] = detailData["inventoryLegCrossReferences"]?[0]?["marketInformation"]?["destination"]?.ToString() ?? DBNull.Value;
                        dr["ConnetingFlightSequence"] = DBNull.Value;
                        dr["ConnecctingFlightSeatNumber"] = DBNull.Value;
                        dr["ConnectingFlightSTD"] = detailData["inventoryLegCrossReferences"]?[0]?["marketInformation"]?["departureDate"]?.ToString() ?? DBNull.Value;

                        dr["ConnectionTime"] = DBNull.Value;

                        // Baggage: best-effort mapping; manifest/{legKey} may include bag info per passenger in other fields
                        dr["BAG COUNT"] = DBNull.Value;
                        dr["BAG WEIGHT"] = DBNull.Value;
                        dr["BAG TAG NUMBER"] = DBNull.Value;
                        dr["BAG_DATE"] = DBNull.Value;
                        dr["TAGGEDTOSTATION"] = DBNull.Value;

                        dtFlightData.Rows.Add(dr);
                    }
                }

                // 4) If dt has rows then perform your existing delete + bulk insert logic (unchanged)
                if (dtFlightData.Rows.Count > 0)
                {
                    SqlCommand cmd1 = new SqlCommand();
                    SqlConnection conn1 = new SqlConnection(RM_LIVEConnectionString);
                    conn1.Open();
                    cmd1.Connection = conn1;

                    // Keep same delete logic as before — STD field from first row
                    cmd1.CommandText = "Delete from  FlightPTMBTMDetails where STD='" + Convert.ToDateTime(dtFlightData.Rows[0]["STD"]).ToString("yyyy-MM-dd HH:mm")
                                        + "' AND Dep ='" + dtFlightData.Rows[0]["DepartureStation"] + "' AND Fltnbr ='" + dtFlightData.Rows[0]["FlightNumber"] + "'";
                    cmd1.ExecuteNonQuery();

                    SqlBulkCopy scb = new SqlBulkCopy(RM_LIVEConnectionString);
                    scb.DestinationTableName = "FlightPTMBTMDetails";

                    // If desired, you can add explicit column mappings here. Left commented for default mapping.
                    // scb.ColumnMappings.Add("PNR","PNR");
                    // scb.ColumnMappings.Add("PassengerID","PassengerID");
                    // ...

                    scb.WriteToServer(dtFlightData);
                    scb.Close();
                    conn1.Close();
                }
            }

            catch (Exception ex)
            {
                flag = false;
                logHelper.LogError("GetAndInsertPTMBTMData Exception", ex.Message);
            }
            finally
            {
                try { conn.Close(); } catch { }
            }
        }

        // Build the DataTable schema matching your SP output
        private static DataTable BuildPTMBTMTable()
        {
            DataTable dt = new DataTable();

            dt.Columns.Add("PNR");
            dt.Columns.Add("PassengerID");
            dt.Columns.Add("Title");
            dt.Columns.Add("PAX NAME");
            dt.Columns.Add("Infant");
            dt.Columns.Add("DepartureStation");
            dt.Columns.Add("HUB STATION");
            dt.Columns.Add("FlightNumber");
            dt.Columns.Add("SEAT NO");
            dt.Columns.Add("SEQUENCE NO");
            dt.Columns.Add("STD", typeof(DateTime));
            dt.Columns.Add("ConnectingFlight");
            dt.Columns.Add("Final Destination");
            dt.Columns.Add("ConnetingFlightSequence");
            dt.Columns.Add("ConnecctingFlightSeatNumber");
            dt.Columns.Add("ConnectingFlightSTD");
            dt.Columns.Add("ConnectionTime");
            dt.Columns.Add("BAG COUNT");
            dt.Columns.Add("BAG WEIGHT");
            dt.Columns.Add("BAG TAG NUMBER");
            dt.Columns.Add("BAG_DATE");
            dt.Columns.Add("TAGGEDTOSTATION");

            return dt;
        }

        // The existing GetFlightDataDetails() method remains unchanged, so your Program.cs loop works as before.
        public static DataTable GetFlightDataDetails()
        {
            logHelper.LogInfo("GetFlightDataDetails", "Step 1:" + DateTime.Now);

            DataSet DataTableSchConfig = new DataSet();
            string Constr = ConfigurationManager.ConnectionStrings["ConnProdDb"].ConnectionString;
            string CommandTimeOutValue = System.Configuration.ConfigurationManager.AppSettings["CommandTimeOut"];
            try
            {
                using (SqlConnection sqlConn = new SqlConnection(Constr))
                {
                    string StrQry = " select  * from T_FlightData where Convert( varchar(10),Case when ESTIMATEDBLOCKOFF is null then STARTTIME else ESTIMATEDBLOCKOFF end,120)= Convert(varchar(10),GETUTCDATE(),120)";
                    StrQry += " and (Case when ESTIMATEDBLOCKOFF is null then STARTTIME else ESTIMATEDBLOCKOFF end  >=Dateadd( Minute,5,GETUTCDATE()  )  ";
                    StrQry += "and Case when ESTIMATEDBLOCKOFF is null then STARTTIME else ESTIMATEDBLOCKOFF end  <= Dateadd( Minute,15,GETUTCDATE()  ) )";

                    using (SqlCommand com = new SqlCommand(StrQry, sqlConn))
                    {
                        using (var da = new SqlDataAdapter(com))
                        {
                            com.CommandType = CommandType.Text;
                            com.CommandTimeout = Convert.ToInt32((!string.IsNullOrEmpty(CommandTimeOutValue) ? CommandTimeOutValue : "500"));
                            sqlConn.Open();
                            da.Fill(DataTableSchConfig);
                            da.Dispose();
                            sqlConn.Close();
                        }
                    }
                }
            }
            catch (Exception Ex)
            {
                throw Ex;
            }
            return DataTableSchConfig.Tables[0];
        }
    }
}
