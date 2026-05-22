using LiveSplit.Model;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml;

namespace LiveSplit.UI.Components
{
    public class CollectorComponent : LogicComponent
    {
        private object ToMs(TimeSpan? t) => t.HasValue
            ? new { TotalMilliseconds = t.Value.TotalMilliseconds }
            : null;

        public override string ComponentName => "SRCTimer";

        private LiveSplitState State { get; set; }
        private SRCTimerSettings Settings { get; set; }

        private readonly HttpClient httpClient;

        // timer_update state
        private bool timerUpdateInProgress = false;
        private bool timerUpdatePending = false;
        private readonly object timerUpdateLock = new object();

        // layout_update state
        private bool layoutUpdateInProgress = false;
        private bool layoutUpdatePending = false;
        private readonly object layoutUpdateLock = new object();

        //private static string SplitWebhookUrl = "http://localhost:3000";
        private static string SplitWebhookUrl = "http://shogunator.ru:3000";
        private string FileUploadBaseUrl = SplitWebhookUrl;

        private string GameName = "";
        private string CategoryName = "";
        private bool TimerPaused = false;
        private bool GameTimerPaused = false;
        private bool WasJustResumed = false;
        private bool WasJustGameResumed = false;

        private System.Timers.Timer aTimer;
        private System.Timers.Timer layoutTimer;

        private TimeSpan CurrentPausedTime = TimeSpan.Zero;
        private TimeSpan TimePausedBeforeResume = TimeSpan.Zero;
        private TimeSpan CurrentPausedGameTime = TimeSpan.Zero;
        private TimeSpan GameTimePausedBeforeResume = TimeSpan.Zero;
        private TimeSpan LastGameTime = TimeSpan.Zero;

        private void aTimer_Elapsed(object sender, System.Timers.ElapsedEventArgs e)
        {
            if (!GameTimerPaused && State.IsGameTimePaused)
            {
                HandleGamePause(sender, e);
            }

            if (GameTimerPaused && !State.IsGameTimePaused)
            {
                HandleGameResume(sender, e);
            }
        }

        private async void layoutTimer_Elapsed(object sender, System.Timers.ElapsedEventArgs e)
        {
            lock (layoutUpdateLock)
            {
                if (layoutUpdateInProgress)
                {
                    layoutUpdatePending = true;
                    return;
                }

                layoutUpdateInProgress = true;
            }

            try
            {
                while (true)
                {
                    lock (layoutUpdateLock)
                    {
                        layoutUpdatePending = false;
                    }

                    try
                    {
                        await UpdateLayoutsData();
                    }
                    catch
                    {
                    }

                    bool shouldSendAgain;

                    lock (layoutUpdateLock)
                    {
                        shouldSendAgain = layoutUpdatePending;
                    }

                    if (!shouldSendAgain)
                        break;
                }
            }
            finally
            {
                lock (layoutUpdateLock)
                {
                    layoutUpdateInProgress = false;
                }
            }
        }

        public CollectorComponent(LiveSplitState state)
        {
            State = state;
            Settings = new SRCTimerSettings();

            httpClient = new HttpClient();
            httpClient.Timeout = TimeSpan.FromSeconds(2);

            SetGameAndCategory();

            State.OnStart += HandleSplit;
            State.OnSplit += HandleSplit;
            State.OnSkipSplit += HandleSplit;
            State.OnUndoSplit += HandleSplit;
            State.OnUndoAllPauses += HandleSplit;
            State.OnPause += HandlePause;
            State.OnResume += HandleResume;
            State.OnReset += HandleReset;

            // Стандартный таймер
            aTimer = new System.Timers.Timer();
            aTimer.Elapsed += new System.Timers.ElapsedEventHandler(aTimer_Elapsed);
            aTimer.Interval = 500;
            aTimer.Start();

            // layout_update timer
            layoutTimer = new System.Timers.Timer();
            layoutTimer.Elapsed += new System.Timers.ElapsedEventHandler(layoutTimer_Elapsed);
            layoutTimer.Interval = 1500;
            layoutTimer.AutoReset = true;
            layoutTimer.Start();
        }

        private void QueueTimerUpdate()
        {
            lock (timerUpdateLock)
            {
                if (timerUpdateInProgress)
                {
                    timerUpdatePending = true;
                    return;
                }

                timerUpdateInProgress = true;
            }

            _ = ProcessTimerUpdateQueue();
        }

        private async Task ProcessTimerUpdateQueue()
        {
            try
            {
                while (true)
                {
                    lock (timerUpdateLock)
                    {
                        timerUpdatePending = false;
                    }

                    try
                    {
                        await UpdateSplitsState();
                    }
                    catch
                    {
                    }

                    bool shouldSendAgain;

                    lock (timerUpdateLock)
                    {
                        shouldSendAgain = timerUpdatePending;
                    }

                    if (!shouldSendAgain)
                        break;
                }
            }
            finally
            {
                lock (timerUpdateLock)
                {
                    timerUpdateInProgress = false;
                }
            }
        }

        public async Task UpdateSplitsState()
        {
            object returnData = buildLiveRunData();

            JavaScriptSerializer serializer = new JavaScriptSerializer();

            var content = new StringContent(
                serializer.Serialize(returnData),
                Encoding.UTF8,
                "application/json"
            );

            await httpClient.PostAsync(
                SplitWebhookUrl + "/timer_update",
                content
            );
        }

        public async Task UpdateLayoutsData()
        {
            try
            {
                List<object> layouts = new List<object>();

                foreach (var lc in State.Layout.LayoutComponents)
                {
                    if (lc.Path == "LiveSplit.Text.dll")
                    {
                        layouts.Add(new
                        {
                            name = lc.Component.ComponentName,
                        });
                    }
                }

                var data = new
                {
                    uploadKey = Settings.UploadKey,
                    password = Settings.Password,
                    layouts = layouts,
                    gameTime = ToMs(State.CurrentTime[TimingMethod.GameTime]),
                    timestamp = DateTime.UtcNow.ToString("o")
                };

                JavaScriptSerializer serializer = new JavaScriptSerializer();

                var content = new StringContent(
                    serializer.Serialize(data),
                    Encoding.UTF8,
                    "application/json"
                );

                await httpClient.PostAsync(
                    SplitWebhookUrl + "/layout_update",
                    content
                );
            }
            catch
            {
            }
        }

        private void SetGameAndCategory()
        {
            GameName = State.Run.GameName;
            CategoryName = State.Run.CategoryName;
        }

        private object buildLiveRunData()
        {
            var run = State.Run;

            TimeSpan? CurrentTime = State.CurrentTime[State.CurrentTimingMethod];

            if (CurrentTime == null)
            {
                CurrentTime = State.CurrentTime[TimingMethod.RealTime];
            }

            List<object> runData = new List<object>();

            var MetaData = new
            {
                game = GameName,
                category = CategoryName,
                platform = run.Metadata.PlatformName,
                region = run.Metadata.RegionName,
                emulator = run.Metadata.UsesEmulator,
                variables = run.Metadata.VariableValueNames
            };

            foreach (var segment in run)
            {
                List<object> comparisons = new List<object>();

                foreach (string key in segment.Comparisons.Keys)
                {
                    comparisons.Add(new
                    {
                        name = key,
                        time = ConvertTime(segment.Comparisons[key])
                    });
                }

                runData.Add(new
                {
                    name = segment.Name,
                    splitTime = ConvertTime(segment.SplitTime),
                    pbSplitTime = ConvertTime(segment.PersonalBestSplitTime),
                    bestPossible = ConvertTime(segment.BestSegmentTime),
                    pbRealTime = ToMs(segment.PersonalBestSplitTime.RealTime),
                    pbGameTime = ToMs(segment.PersonalBestSplitTime.GameTime),
                    bsRealTime = ToMs(segment.BestSegmentTime.RealTime),
                    bsGameTime = ToMs(segment.BestSegmentTime.GameTime),
                    realTimeSplit = ToMs(segment.SplitTime.RealTime),
                    gameTimeSplit = ToMs(segment.SplitTime.GameTime),
                    comparisons = comparisons,
                    timestamp = DateTime.UtcNow.ToString("o")
                });
            }

            return new
            {
                metadata = MetaData,
                currentTime = new
                {
                    RealTime = ToMs(State.CurrentTime[TimingMethod.RealTime]),
                    GameTime = ToMs(State.CurrentTime[TimingMethod.GameTime])
                },
                currentSplitName = State.CurrentSplit != null ? State.CurrentSplit.Name : "",
                currentSplitIndex = State.CurrentSplitIndex,
                timingMethod = State.CurrentTimingMethod,
                currentDuration = State.CurrentAttemptDuration.TotalMilliseconds,
                startTime = State.AttemptStarted.Time.ToUniversalTime(),
                endTime = State.AttemptEnded.Time.ToUniversalTime(),
                uploadKey = Settings.UploadKey,
                    password = Settings.Password,
                isPaused = TimerPaused,
                GameTimerPaused = GameTimerPaused,
                IsGameTimePaused = State.IsGameTimePaused,
                totalPauseTime = ToMs(State.PauseTime),
                currentPauseTime = ToMs(TimePausedBeforeResume),
                currentPauseGameTime = ToMs(State.GameTimePauseTime),
                timePausedAt = State.TimePausedAt.TotalMilliseconds,
                wasJustResumed = WasJustResumed,
                currentComparison = State.CurrentComparison,
                runData = runData,
            };
        }

        private double? ConvertTime(Time time)
        {
            if (time[State.CurrentTimingMethod] == null)
                return null;

            TimeSpan timeSpan = (TimeSpan)time[State.CurrentTimingMethod];

            return timeSpan.TotalMilliseconds;
        }

        public async void HandlePause(object sender, object e)
        {
            TimerPaused = true;
            HandleSplit(sender, e);
        }

        public async void HandleGamePause(object sender, object e)
        {
            GameTimerPaused = true;
            HandleSplit(sender, e);
        }

        public async void HandleResume(object sender, object e)
        {
            TimePausedBeforeResume = (TimeSpan)(State.PauseTime - CurrentPausedTime);
            CurrentPausedTime = (TimeSpan)State.PauseTime;

            TimerPaused = false;
            WasJustResumed = true;

            HandleSplit(sender, e);
        }

        public async void HandleGameResume(object sender, object e)
        {
            GameTimePausedBeforeResume =
                (TimeSpan)(State.GameTimePauseTime - CurrentPausedGameTime);

            CurrentPausedGameTime = (TimeSpan)State.GameTimePauseTime;

            GameTimerPaused = false;
            WasJustGameResumed = true;

            HandleSplit(sender, e);
        }

        public async void HandleSplit(object sender, object e)
        {
            SetGameAndCategory();

            if (!AreSplitsValid())
                return;

            try
            {
                QueueTimerUpdate();

                if (State.CurrentSplitIndex == State.Run.Count)
                {
                    await UploadSplits();
                }
            }
            catch
            {
            }

            WasJustResumed = false;
            WasJustGameResumed = false;
        }

        public async void HandleReset(object sender, TimerPhase value)
        {
            SetGameAndCategory();

            TimerPaused = false;
            GameTimerPaused = false;

            if (!AreSplitsValid())
                return;

            try
            {
                QueueTimerUpdate();
                await UploadSplits();
            }
            catch
            {
            }
        }

        private bool AreSplitsValid()
        {
            return true;
        }

        public async Task UploadSplits()
        {
            string FileName =
                HttpUtility.UrlEncode(GameName)
                + "-"
                + HttpUtility.UrlEncode(CategoryName)
                + ".lss";

            string FileUploadUrl = FileUploadBaseUrl + "/" + Settings.UploadKey;

            try
            {
                var result = await httpClient.GetAsync(SplitWebhookUrl);

                var responseBody = await result.Content.ReadAsStringAsync();

                JavaScriptSerializer ser = new JavaScriptSerializer();

                var JSONObj =
                    ser.Deserialize<Dictionary<string, string>>(responseBody);

                string url = HttpUtility.UrlDecode(JSONObj["url"]);

                string correctlyEncodedUrl = EncodeUrl(url);

                StringContent content =
                    new StringContent(XmlRunAsString());

                content.Headers.ContentDisposition =
                    new System.Net.Http.Headers.ContentDispositionHeaderValue(
                        "attachment"
                    );

                await httpClient.PutAsync(correctlyEncodedUrl, content);
            }
            catch
            {
            }
        }

        private string EncodeUrl(string url)
        {
            string[] urlParts =
                url.Split('&')
                    .Select(urlPart =>
                        urlPart.StartsWith("X-Amz-Credential")
                        || urlPart.StartsWith("X-Amz-Security-Token")
                        || urlPart.StartsWith("X-Amz-SignedHeaders")
                            ? HttpUtility.UrlEncode(urlPart).Replace("%3d", "=")
                            : urlPart
                    )
                    .ToArray();

            string newUrl =
                string.Join("&", urlParts)
                    .Replace(GameName, HttpUtility.UrlEncode(GameName))
                    .Replace(CategoryName, HttpUtility.UrlEncode(CategoryName));

            string username =
                newUrl.Replace("http://46.188.86.40:5000", "")
                    .Split('/')[0];

            return newUrl.Replace(
                username,
                HttpUtility.UrlEncode(username)
            );
        }

        private string XmlRunAsString()
        {
            Model.RunSavers.XMLRunSaver runSaver =
                new Model.RunSavers.XMLRunSaver();

            System.IO.MemoryStream stream =
                new System.IO.MemoryStream();

            runSaver.Save(State.Run, stream);

            return Encoding.UTF8.GetString(stream.ToArray());
        }

        public override void Dispose()
        {
            State.OnStart -= HandleSplit;
            State.OnSplit -= HandleSplit;
            State.OnSkipSplit -= HandleSplit;
            State.OnUndoSplit -= HandleSplit;
            State.OnReset -= HandleReset;

            aTimer.Stop();
            aTimer.Dispose();

            layoutTimer.Stop();
            layoutTimer.Dispose();

            httpClient.Dispose();
        }

        public override XmlNode GetSettings(XmlDocument document)
            => Settings.GetSettings(document);

        public override Control GetSettingsControl(LayoutMode mode)
        {
            Settings.Mode = mode;
            return Settings;
        }

        public override void SetSettings(XmlNode settings)
            => Settings.SetSettings(settings);

        public override void Update(
            IInvalidator invalidator,
            LiveSplitState state,
            float width,
            float height,
            LayoutMode mode
        )
        {
        }
    }
}
