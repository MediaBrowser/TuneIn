using System;
using System.IO;
using System.Threading.Tasks;
using MediaBrowser.Plugins.TuneIn.Configuration;
using Xunit;

namespace MediaBrowser.Plugins.TuneIn.Tests
{
    public class SchedulePersistenceTests
    {
        [Fact]
        public void DueDateSurvivesRestartAndDisabledScheduleIsRemoved()
        {
            var path = Path.Combine(Path.GetTempPath(), "tunein-schedule-" + Guid.NewGuid().ToString("N"));
            var now = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "talk", IntervalHours = 6 });
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var store = new TuneInRefreshStore(path);
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => null,
                (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                (_, __, ___, ____) => Task.CompletedTask, null, clock: () => now);
            try
            {
                using (var refresh = Create()) refresh.CheckSchedules();
                var due = Assert.Single(store.ReadSchedules().Slots).DueUtc;
                Assert.Equal(now.AddHours(6), due);
                now = now.AddHours(2);
                using (var refresh = Create()) refresh.CheckSchedules();
                Assert.Equal(due, Assert.Single(store.ReadSchedules().Slots).DueUtc);
                config.RefreshSchedules.Clear();
                using (var refresh = Create()) refresh.CheckSchedules();
                Assert.Null(store.ReadSchedules());
                Assert.False(File.Exists(path + ".schedule"));
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".schedule");
            }
        }

        [Fact]
        public void ChangingIntervalReplansAndInvalidStateIsReplaced()
        {
            var path = Path.Combine(Path.GetTempPath(), "tunein-schedule-" + Guid.NewGuid().ToString("N"));
            var now = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "talk", IntervalHours = 6 });
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var store = new TuneInRefreshStore(path);
            TuneInRefresh Create() => new TuneInRefresh(directory, store, () => null,
                (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                (_, __, ___, ____) => Task.CompletedTask, null, clock: () => now);
            try
            {
                File.WriteAllText(path + ".schedule", "<invalid>");
                using (var refresh = Create()) refresh.CheckSchedules();
                Assert.Equal(now.AddHours(6), Assert.Single(store.ReadSchedules().Slots).DueUtc);
                config.RefreshSchedules[0].IntervalHours = 12;
                now = now.AddHours(1);
                using (var refresh = Create()) refresh.CheckSchedules();
                Assert.Equal(now.AddHours(12), Assert.Single(store.ReadSchedules().Slots).DueUtc);
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".schedule");
            }
        }

        [Fact]
        public void FailedScheduleWriteIsRetriedWithoutReplanningTheDueDate()
        {
            var root = Path.Combine(Path.GetTempPath(), "tunein-schedule-retry-" + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(root, "refresh.xml");
            var now = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
            var config = new PluginConfiguration { SchemaVersion = 1, ConfigurationCompleted = true, EnableTalk = true };
            config.RefreshSchedules.Add(new CategoryRefreshSchedule { Category = "talk", IntervalHours = 6 });
            var directory = new TuneInDirectory(() => config, (_, __) => throw new InvalidOperationException());
            var store = new TuneInRefreshStore(path);
            try
            {
                File.WriteAllText(root, "not a directory");
                using var refresh = new TuneInRefresh(directory, store, () => null,
                    (_, __, ___, ____, _____) => throw new InvalidOperationException(),
                    (_, __, ___, ____) => Task.CompletedTask, null, clock: () => now);
                refresh.CheckSchedules();
                File.Delete(root);
                Directory.CreateDirectory(root);
                now = now.AddHours(1);
                refresh.CheckSchedules();
                Assert.Equal(now.AddHours(5), Assert.Single(store.ReadSchedules().Slots).DueUtc);
            }
            finally
            {
                if (File.Exists(root)) File.Delete(root);
                if (Directory.Exists(root))
                {
                    File.Delete(path + ".schedule");
                    Directory.Delete(root);
                }
            }
        }
    }
}
