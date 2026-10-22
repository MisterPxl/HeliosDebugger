using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Astra.Helios.Tests
{
    /// <summary>
    /// Coverage for the profiler sampler, the dynamic options registry, value conversion/formatting and
    /// the widget/graph scaling helpers (STATUS.md open item #2).
    /// </summary>
    public sealed class HeliosProfilerAndDynamicOptionsTests
    {
        private const string TestCategory = "ProfilerAndDynamicOptionsTests";

        private enum Mode
        {
            Low,
            Medium,
            High
        }

        // ---------------------------------------------------------------- profiler sample

        [Test]
        public void ProfilerSampleFromLegacyConstructorMarksMemoryBreakdownUnavailable()
        {
            HeliosProfilerSample sample = new HeliosProfilerSample(10f, 100L, 20L, 3L, 4L);

            Assert.That(sample.FrameMs, Is.EqualTo(10f));
            Assert.That(sample.Fps, Is.EqualTo(100f).Within(0.001f));
            Assert.That(sample.TotalMemory, Is.EqualTo(100L));
            Assert.That(sample.UsedMemory, Is.EqualTo(100L));
            Assert.That(sample.ManagedMemory, Is.EqualTo(-1L));
            Assert.That(sample.ReservedMemory, Is.EqualTo(-1L));
            Assert.That(sample.GcAllocated, Is.EqualTo(20L));
            Assert.That(sample.DrawCalls, Is.EqualTo(3L));
            Assert.That(sample.ScriptsTime, Is.EqualTo(4L));
        }

        [Test]
        public void ProfilerSampleKeepsEveryFieldOfTheFullConstructor()
        {
            HeliosProfilerSample sample = new HeliosProfilerSample(16.67f, 1000L, 600L, 2000L, 128L, 42L, 7L);

            Assert.That(sample.UsedMemory, Is.EqualTo(1000L));
            Assert.That(sample.ManagedMemory, Is.EqualTo(600L));
            Assert.That(sample.ReservedMemory, Is.EqualTo(2000L));
            Assert.That(sample.GcAllocated, Is.EqualTo(128L));
            Assert.That(sample.DrawCalls, Is.EqualTo(42L));
            Assert.That(sample.ScriptsTime, Is.EqualTo(7L));
            Assert.That(sample.Fps, Is.EqualTo(1000f / 16.67f).Within(0.001f));
        }

        [TestCase(0f)]
        [TestCase(-5f)]
        public void ProfilerSampleReportsZeroFpsForNonPositiveFrameTime(float frameMs)
        {
            Assert.That(new HeliosProfilerSample(frameMs, 0L, 0L, 0L, 0L).Fps, Is.Zero);
        }

        // ---------------------------------------------------------------- profiler sampler

        [Test]
        public void ProfilerSamplerStartsEmpty()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(60))
            {
                Assert.That(sampler.History, Is.Empty);
                Assert.That(sampler.Latest, Is.Null);
            }
        }

        [Test]
        public void ProfilerSamplerRecordsFrameTimeInMilliseconds()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(60))
            {
                sampler.Tick(0.02f);
                sampler.Tick(0.04f);

                Assert.That(sampler.History.Count, Is.EqualTo(2));
                Assert.That(sampler.History[0].FrameMs, Is.EqualTo(20f).Within(0.01f));
                Assert.That(sampler.Latest, Is.SameAs(sampler.History[1]));
                Assert.That(sampler.Latest.FrameMs, Is.EqualTo(40f).Within(0.01f));
                Assert.That(sampler.Latest.Fps, Is.EqualTo(25f).Within(0.01f));
            }
        }

        [Test]
        public void ProfilerSamplerClampsZeroDeltaToAPositiveFrameTime()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(60))
            {
                sampler.Tick(0f);
                sampler.Tick(-1f);

                Assert.That(sampler.History.All((HeliosProfilerSample s) => s.FrameMs > 0f), Is.True);
                Assert.That(sampler.History.All((HeliosProfilerSample s) => s.Fps > 0f), Is.True);
            }
        }

        [Test]
        public void ProfilerSamplerRingBufferKeepsTheNewestSamplesWhenFull()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(30))
            {
                for (int i = 1; i <= 45; i++)
                    sampler.Tick(i / 1000f);

                Assert.That(sampler.History.Count, Is.EqualTo(30));
                Assert.That(sampler.History[0].FrameMs, Is.EqualTo(16f).Within(0.01f), "Oldest retained sample after wrap-around.");
                Assert.That(sampler.Latest.FrameMs, Is.EqualTo(45f).Within(0.01f));
                for (int i = 1; i < sampler.History.Count; i++)
                    Assert.That(sampler.History[i].FrameMs, Is.GreaterThan(sampler.History[i - 1].FrameMs));
            }
        }

        [Test]
        public void ProfilerSamplerCapacityHasAMinimumOfThirty()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(1))
            {
                for (int i = 0; i < 100; i++)
                    sampler.Tick(0.016f);

                Assert.That(sampler.History.Count, Is.EqualTo(30));
            }
        }

        [Test]
        public void ProfilerSamplerSetCapacityTrimsOldestSamplesAndGrowsAgain()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(100))
            {
                for (int i = 1; i <= 80; i++)
                    sampler.Tick(i / 1000f);

                sampler.SetCapacity(40);
                Assert.That(sampler.History.Count, Is.EqualTo(40));
                Assert.That(sampler.History[0].FrameMs, Is.EqualTo(41f).Within(0.01f));
                Assert.That(sampler.Latest.FrameMs, Is.EqualTo(80f).Within(0.01f));

                sampler.SetCapacity(0);
                Assert.That(sampler.History.Count, Is.EqualTo(30), "Capacity is clamped to the minimum.");

                sampler.SetCapacity(200);
                for (int i = 0; i < 100; i++)
                    sampler.Tick(0.016f);
                Assert.That(sampler.History.Count, Is.EqualTo(130));
            }
        }

        [Test]
        public void ProfilerSamplerResetClearsHistoryAndKeepsRecording()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(60))
            {
                sampler.Tick(0.016f);
                sampler.Reset();

                Assert.That(sampler.History, Is.Empty);
                Assert.That(sampler.Latest, Is.Null);
                Assert.That(sampler.ExportText(), Is.Empty);

                sampler.Tick(0.016f);
                Assert.That(sampler.History.Count, Is.EqualTo(1));
            }
        }

        [Test]
        public void ProfilerSamplerRecordsAllocationAndDrawCallCountersAsNonNegativeOrUnavailable()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(60))
            {
                sampler.Tick(0.016f);
                HeliosProfilerSample sample = sampler.Latest;

                // Counters read -1 when the recorder is unavailable (player without profiler support).
                Assert.That(sample.GcAllocated, Is.GreaterThanOrEqualTo(-1L));
                Assert.That(sample.DrawCalls, Is.GreaterThanOrEqualTo(-1L));
                Assert.That(sample.UsedMemory, Is.GreaterThanOrEqualTo(-1L));
                Assert.That(sample.ManagedMemory, Is.GreaterThanOrEqualTo(-1L));
                Assert.That(sample.ReservedMemory, Is.GreaterThanOrEqualTo(-1L));
                Assert.That(sample.ScriptsTime, Is.GreaterThanOrEqualTo(-1L));
            }
        }

        [Test]
        public void ProfilerSamplerStopsRecordingAfterDispose()
        {
            HeliosProfilerSampler sampler = new HeliosProfilerSampler(60);
            sampler.Tick(0.016f);
            sampler.Dispose();

            sampler.Tick(0.016f);
            Assert.That(sampler.History.Count, Is.EqualTo(1));
            Assert.DoesNotThrow(() => sampler.Dispose());
        }

        [Test]
        public void ProfilerSamplerExportWritesOneLinePerSample()
        {
            using (HeliosProfilerSampler sampler = new HeliosProfilerSampler(60))
            {
                for (int i = 0; i < 3; i++)
                    sampler.Tick(0.016f);

                string[] lines = sampler.ExportText().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                Assert.That(lines.Length, Is.EqualTo(3));
                for (int i = 0; i < lines.Length; i++)
                {
                    Assert.That(lines[i], Does.StartWith("FrameMs="));
                    Assert.That(lines[i], Does.Contain("GcAllocated="));
                    Assert.That(lines[i], Does.Contain("DrawCalls="));
                }
            }
        }

        // ---------------------------------------------------------------- dynamic option definitions

        [Test]
        public void OptionDefinitionRejectsNullGetterAndUnsupportedTypes()
        {
            Assert.Throws<ArgumentNullException>(() => new HeliosOptionDefinition<int>("X", null));
            Assert.Throws<NotSupportedException>(() => new HeliosOptionDefinition<object>("X", () => new object()));
        }

        [Test]
        public void OptionDefinitionAppliesDefaultsForBlankMetadata()
        {
            HeliosOptionDefinition<int> option = new HeliosOptionDefinition<int>("  ", () => 1, null, "", null);

            Assert.That(option.DisplayName, Is.EqualTo("Int32"));
            Assert.That(option.Category, Is.EqualTo("General"));
            Assert.That(option.Description, Is.Empty);
            Assert.That(option.IsReadOnly, Is.True);
            Assert.That(option.ValueKind, Is.EqualTo(HeliosOptionValueKind.Integer));
            Assert.That(option.ValueType, Is.EqualTo(typeof(int)));
        }

        [Test]
        public void OptionDefinitionReadCallbackIsLive()
        {
            int value = 3;
            HeliosOptionDefinition<int> option = HeliosOptionDefinition.Create<int>("Live", () => value, null, TestCategory);

            Assert.That(option.GetValue(), Is.EqualTo(3));
            value = 9;
            Assert.That(option.GetValue(), Is.EqualTo(9));
            Assert.That(option.GetDisplayValue(), Is.EqualTo("9"));
        }

        [Test]
        public void OptionDefinitionWriteCallbackReceivesParsedValue()
        {
            int value = 1;
            HeliosOptionDefinition<int> option = HeliosOptionDefinition.Create<int>("Writable", () => value, (int v) => value = v, TestCategory);

            Assert.That(option.IsReadOnly, Is.False);
            Assert.That(option.TrySetFromString("42"), Is.True);
            Assert.That(value, Is.EqualTo(42));
        }

        [Test]
        public void OptionDefinitionRejectsInvalidTextWithoutChangingTheValue()
        {
            int value = 5;
            HeliosOptionDefinition<int> option = HeliosOptionDefinition.Create<int>("Writable", () => value, (int v) => value = v, TestCategory);

            LogAssert.Expect(LogType.Warning, new Regex("rejected value 'abc'"));
            Assert.That(option.TrySetFromString("abc"), Is.False);
            Assert.That(value, Is.EqualTo(5));
        }

        [Test]
        public void ReadOnlyOptionIgnoresEveryMutation()
        {
            bool flag = true;
            HeliosOptionDefinition<bool> option = HeliosOptionDefinition.Create<bool>("Flag", () => flag, null, TestCategory);

            Assert.That(option.TrySetFromString("false"), Is.False);
            Assert.DoesNotThrow(() => option.Adjust(1f));
            Assert.DoesNotThrow(() => option.ToggleBoolean());
            Assert.DoesNotThrow(() => option.CycleEnum());
            Assert.DoesNotThrow(() => option.Reset());
            Assert.That(flag, Is.True);
        }

        [Test]
        public void OptionDefinitionResetRestoresTheValueSeenAtCreation()
        {
            int value = 7;
            HeliosOptionDefinition<int> option = HeliosOptionDefinition.Create<int>("Resettable", () => value, (int v) => value = v, TestCategory);

            value = 100;
            option.Reset();
            Assert.That(value, Is.EqualTo(7));
        }

        [Test]
        public void IntegerAdjustmentStepsAndClampsToTheRange()
        {
            int value = 9;
            HeliosOptionDefinition<int> option = new HeliosOptionDefinition<int>(
                "Ranged", () => value, (int v) => value = v, TestCategory, null, 0, new HeliosRangeAttribute(0f, 10f, 3f));

            option.Adjust(1f);
            Assert.That(value, Is.EqualTo(10), "Clamped to the maximum.");

            value = 2;
            option.Adjust(-1f);
            Assert.That(value, Is.EqualTo(0), "Clamped to the minimum.");

            value = 4;
            option.Adjust(1f);
            Assert.That(value, Is.EqualTo(7));
        }

        [Test]
        public void IntegerAdjustmentWithoutRangeStepsByOne()
        {
            int value = 5;
            HeliosOptionDefinition<int> option = HeliosOptionDefinition.Create<int>("Plain", () => value, (int v) => value = v, TestCategory);

            option.Adjust(1f);
            option.Adjust(1f);
            option.Adjust(-1f);
            Assert.That(value, Is.EqualTo(6));
        }

        [Test]
        public void FloatAdjustmentClampsToTheRange()
        {
            float value = 0.9f;
            HeliosOptionDefinition<float> option = new HeliosOptionDefinition<float>(
                "Slider", () => value, (float v) => value = v, TestCategory, null, 0, new HeliosRangeAttribute(0f, 1f, 0.25f));

            option.Adjust(1f);
            Assert.That(value, Is.EqualTo(1f).Within(0.0001f));

            value = 0.1f;
            option.Adjust(-1f);
            Assert.That(value, Is.EqualTo(0f).Within(0.0001f));

            value = 0.5f;
            option.Adjust(1f);
            Assert.That(value, Is.EqualTo(0.75f).Within(0.0001f));
        }

        [Test]
        public void BooleanOptionToggles()
        {
            bool value = false;
            HeliosOptionDefinition<bool> option = HeliosOptionDefinition.Create<bool>("Toggle", () => value, (bool v) => value = v, TestCategory);

            option.ToggleBoolean();
            Assert.That(value, Is.True);
            option.ToggleBoolean();
            Assert.That(value, Is.False);
        }

        [Test]
        public void EnumOptionCyclesAndWraps()
        {
            Mode value = Mode.Medium;
            HeliosOptionDefinition<Mode> option = HeliosOptionDefinition.Create<Mode>("Mode", () => value, (Mode v) => value = v, TestCategory);

            Assert.That(option.ValueKind, Is.EqualTo(HeliosOptionValueKind.Enum));
            option.CycleEnum();
            Assert.That(value, Is.EqualTo(Mode.High));
            option.CycleEnum();
            Assert.That(value, Is.EqualTo(Mode.Low), "Wraps to the first value.");
            Assert.That(option.GetDisplayValue(), Is.EqualTo("Low"));
        }

        [Test]
        public void DynamicActionRunsAndReportsFailures()
        {
            int runs = 0;
            HeliosDynamicActionDefinition ok = HeliosOptionDefinition.FromMethod("Run", () => runs++, TestCategory, 2);
            HeliosDynamicActionDefinition failing = HeliosOptionDefinition.FromMethod("Fail", () => throw new InvalidOperationException("boom"), TestCategory);

            HeliosActionResult success = ok.Invoke();
            HeliosActionResult failure = failing.Invoke(new List<string>());

            Assert.That(success.Success, Is.True);
            Assert.That(runs, Is.EqualTo(1));
            Assert.That(ok.Order, Is.EqualTo(2));
            Assert.That(ok.Parameters, Is.Empty);
            Assert.That(failure.Success, Is.False);
            Assert.That(failure.Message, Is.EqualTo("boom"));
            Assert.That(failure.Exception, Is.TypeOf<InvalidOperationException>());
            Assert.Throws<ArgumentNullException>(() => new HeliosDynamicActionDefinition("X", null));
        }

        // ---------------------------------------------------------------- dynamic container

        [Test]
        public void ContainerIgnoresNullAndDuplicateRegistrationsAndNotifiesOnChanges()
        {
            HeliosDynamicOptionContainer container = new HeliosDynamicOptionContainer();
            List<string> events = new List<string>();
            container.OptionAdded += (IHeliosValueOption o) => events.Add("+" + o.DisplayName);
            container.OptionRemoved += (IHeliosValueOption o) => events.Add("-" + o.DisplayName);
            container.ActionAdded += (IHeliosActionOption a) => events.Add("+a:" + a.DisplayName);
            container.ActionRemoved += (IHeliosActionOption a) => events.Add("-a:" + a.DisplayName);
            HeliosOptionDefinition<int> option = container.AddOption<int>("One", () => 1, null, TestCategory);
            HeliosDynamicActionDefinition action = container.AddAction("Do", () => { }, TestCategory);

            Assert.That(container.IsDynamic, Is.True);
            Assert.That(container.AddOption((IHeliosValueOption)null), Is.False);
            Assert.That(container.AddOption(option), Is.False, "Same instance is not added twice.");
            Assert.That(container.AddAction((IHeliosActionOption)null), Is.False);
            Assert.That(container.AddAction(action), Is.False);
            Assert.That(container.RemoveOption(option), Is.True);
            Assert.That(container.RemoveOption(option), Is.False);
            Assert.That(container.RemoveAction(action), Is.True);
            Assert.That(container.RemoveAction(null), Is.False);
            Assert.That(events, Is.EqualTo(new[] { "+One", "+a:Do", "-One", "-a:Do" }));
            Assert.That(container.GetOptions(), Is.Empty);
            Assert.That(container.GetActions(), Is.Empty);
        }

        // ---------------------------------------------------------------- options registry

        [Test]
        public void RegistryExposesContainerOptionsGroupedAndOrderedByCategoryThenOrderThenName()
        {
            using (HeliosOptionsRegistry registry = new HeliosOptionsRegistry())
            {
                HeliosDynamicOptionContainer container = new HeliosDynamicOptionContainer();
                container.AddOption<int>("Zulu", () => 0, null, TestCategory + "/B", 0);
                container.AddOption<int>("Beta", () => 0, null, TestCategory + "/A", 5);
                container.AddOption<int>("Alpha", () => 0, null, TestCategory + "/A", 5);
                container.AddOption<int>("First", () => 0, null, TestCategory + "/A", 1);

                registry.RegisterOptionContainer(container);

                Assert.That(OwnOptions(registry).Select((IHeliosValueOption o) => o.DisplayName),
                    Is.EqualTo(new[] { "First", "Alpha", "Beta", "Zulu" }));
                Assert.That(OwnOptions(registry).Select((IHeliosValueOption o) => o.Category).Distinct(),
                    Is.EqualTo(new[] { TestCategory + "/A", TestCategory + "/B" }));
            }
        }

        [Test]
        public void RegistryRegistersAndUnregistersContainersAndIgnoresDuplicates()
        {
            using (HeliosOptionsRegistry registry = new HeliosOptionsRegistry())
            {
                HeliosDynamicOptionContainer container = new HeliosDynamicOptionContainer();
                container.AddOption<int>("Only", () => 1, null, TestCategory);
                int changes = 0;
                registry.Changed += () => changes++;

                registry.RegisterOptionContainer(container);
                registry.RegisterOptionContainer(container);
                registry.RegisterOptionContainer(null);
                Assert.That(changes, Is.EqualTo(1), "Duplicate and null registrations are ignored.");
                Assert.That(OwnOptions(registry).Count(), Is.EqualTo(1));

                Assert.That(registry.UnregisterOptionContainer(container), Is.True);
                Assert.That(registry.UnregisterOptionContainer(container), Is.False);
                Assert.That(changes, Is.EqualTo(2));
                Assert.That(OwnOptions(registry), Is.Empty);
            }
        }

        [Test]
        public void RegistryFollowsDynamicContainerChangesAndStopsAfterUnregister()
        {
            using (HeliosOptionsRegistry registry = new HeliosOptionsRegistry())
            {
                HeliosDynamicOptionContainer container = new HeliosDynamicOptionContainer();
                registry.RegisterOptionContainer(container);
                int revision = registry.Revision;

                HeliosOptionDefinition<int> option = container.AddOption<int>("Late", () => 1, null, TestCategory);
                Assert.That(OwnOptions(registry).Single(), Is.SameAs(option));
                Assert.That(registry.Revision, Is.GreaterThan(revision));

                container.RemoveOption(option);
                Assert.That(OwnOptions(registry), Is.Empty);

                registry.UnregisterOptionContainer(container);
                int afterUnregister = registry.Revision;
                container.AddOption<int>("Orphan", () => 1, null, TestCategory);
                Assert.That(registry.Revision, Is.EqualTo(afterUnregister));
                Assert.That(OwnOptions(registry), Is.Empty);
            }
        }

        [Test]
        public void RegistryKeepsDistinctOptionsSharingADisplayName()
        {
            using (HeliosOptionsRegistry registry = new HeliosOptionsRegistry())
            {
                HeliosOptionDefinition<int> first = HeliosOptionDefinition.Create<int>("Same", () => 1, null, TestCategory);
                HeliosOptionDefinition<int> second = HeliosOptionDefinition.Create<int>("Same", () => 2, null, TestCategory);

                registry.AddOption(first);
                registry.AddOption(second);
                registry.AddOption(first);

                List<IHeliosValueOption> own = OwnOptions(registry).ToList();
                Assert.That(own.Count, Is.EqualTo(2));
                Assert.That(own.Select((IHeliosValueOption o) => o.GetValue()), Is.EquivalentTo(new object[] { 1, 2 }));
            }
        }

        [Test]
        public void RegistryDirectOptionsAndActionsCanBeAddedAndRemoved()
        {
            using (HeliosOptionsRegistry registry = new HeliosOptionsRegistry())
            {
                HeliosOptionDefinition<bool> option = HeliosOptionDefinition.Create<bool>("Direct", () => true, null, TestCategory);
                HeliosDynamicActionDefinition action = HeliosOptionDefinition.FromMethod("DirectAction", () => { }, TestCategory);

                Assert.That(registry.RemoveOption(option), Is.False, "Nothing registered yet.");
                registry.AddOption(option);
                registry.AddOption(action);
                registry.AddOption((IHeliosValueOption)null);
                registry.AddOption((IHeliosActionOption)null);

                Assert.That(OwnOptions(registry).Single(), Is.SameAs(option));
                Assert.That(registry.Actions.Count((IHeliosActionOption a) => a.Category == TestCategory), Is.EqualTo(1));
                Assert.That(registry.RemoveOption(option), Is.True);
                Assert.That(registry.RemoveOption(action), Is.True);
                Assert.That(OwnOptions(registry), Is.Empty);
                Assert.That(registry.Actions.Any((IHeliosActionOption a) => a.Category == TestCategory), Is.False);
            }
        }

        [Test]
        public void RegistryChangedFiresForEachMutation()
        {
            using (HeliosOptionsRegistry registry = new HeliosOptionsRegistry())
            {
                int changes = 0;
                registry.Changed += () => changes++;
                HeliosOptionDefinition<int> option = HeliosOptionDefinition.Create<int>("Notify", () => 1, null, TestCategory);

                registry.AddOption(option);
                int afterAdd = changes;
                registry.RemoveOption(option);

                Assert.That(afterAdd, Is.GreaterThanOrEqualTo(1));
                Assert.That(changes, Is.GreaterThan(afterAdd));
            }
        }

        [Test]
        public void RegistryDisposeDropsEveryRegistration()
        {
            HeliosOptionsRegistry registry = new HeliosOptionsRegistry();
            registry.AddOption(HeliosOptionDefinition.Create<int>("Gone", () => 1, null, TestCategory));
            Assert.That(OwnOptions(registry).Count(), Is.EqualTo(1));

            registry.Dispose();

            Assert.That(OwnOptions(registry), Is.Empty);
        }

        private static IEnumerable<IHeliosValueOption> OwnOptions(HeliosOptionsRegistry registry)
        {
            return registry.Options.Where((IHeliosValueOption o) => o.Category.StartsWith(TestCategory, StringComparison.Ordinal));
        }

        // ---------------------------------------------------------------- value conversion & formatting

        [TestCase(typeof(bool), HeliosOptionValueKind.Boolean)]
        [TestCase(typeof(string), HeliosOptionValueKind.String)]
        [TestCase(typeof(int), HeliosOptionValueKind.Integer)]
        [TestCase(typeof(ulong), HeliosOptionValueKind.Integer)]
        [TestCase(typeof(float), HeliosOptionValueKind.Float)]
        [TestCase(typeof(decimal), HeliosOptionValueKind.Float)]
        [TestCase(typeof(Vector2), HeliosOptionValueKind.Vector2)]
        [TestCase(typeof(Vector3), HeliosOptionValueKind.Vector3)]
        [TestCase(typeof(Color), HeliosOptionValueKind.Color)]
        [TestCase(typeof(HeliosLogLevel), HeliosOptionValueKind.Enum)]
        [TestCase(typeof(object), HeliosOptionValueKind.Unsupported)]
        [TestCase(null, HeliosOptionValueKind.Unsupported)]
        public void ConverterClassifiesValueKinds(Type type, HeliosOptionValueKind expected)
        {
            Assert.That(HeliosOptionValueConverter.GetValueKind(type), Is.EqualTo(expected));
            Assert.That(HeliosOptionValueConverter.IsSupported(type), Is.EqualTo(expected != HeliosOptionValueKind.Unsupported));
        }

        [Test]
        public void ConverterParsesInvariantNumbersAndRejectsGarbage()
        {
            object parsed;

            Assert.That(HeliosOptionValueConverter.TryConvertFromString("12", typeof(int), out parsed), Is.True);
            Assert.That(parsed, Is.EqualTo(12));
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("1.5", typeof(float), out parsed), Is.True);
            Assert.That(parsed, Is.EqualTo(1.5f));
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("TRUE", typeof(bool), out parsed), Is.True);
            Assert.That(parsed, Is.EqualTo(true));
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("abc", typeof(int), out parsed), Is.False);
            Assert.That(parsed, Is.Null);
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("300", typeof(byte), out parsed), Is.False, "Overflow is rejected.");
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("x", typeof(object), out parsed), Is.False);
        }

        [Test]
        public void ConverterTreatsNullTextAsEmptyString()
        {
            Assert.That(HeliosOptionValueConverter.ConvertFromString(null, typeof(string)), Is.EqualTo(string.Empty));
            Assert.Throws<ArgumentNullException>(() => HeliosOptionValueConverter.ConvertFromString("x", null));
        }

        [Test]
        public void ConverterParsesEnumsIgnoringCase()
        {
            Assert.That(HeliosOptionValueConverter.ConvertFromString("warning", typeof(HeliosLogLevel)), Is.EqualTo(HeliosLogLevel.Warning));
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("Nope", typeof(HeliosLogLevel), out object value), Is.False);
            Assert.That(value, Is.Null);
        }

        [Test]
        public void ConverterParsesVectorsWithOrWithoutParenthesesAndChecksComponentCount()
        {
            Assert.That(HeliosOptionValueConverter.ConvertFromString("(1, 2)", typeof(Vector2)), Is.EqualTo(new Vector2(1f, 2f)));
            Assert.That(HeliosOptionValueConverter.ConvertFromString("1,2,3", typeof(Vector3)), Is.EqualTo(new Vector3(1f, 2f, 3f)));
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("1,2,3", typeof(Vector2), out object value), Is.False);
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("1,2", typeof(Vector3), out value), Is.False);
            Assert.That(HeliosOptionValueConverter.TryConvertFromString("1,2", typeof(Color), out value), Is.False);
        }

        [Test]
        public void ConverterFormatsValuesInvariantly()
        {
            Assert.That(HeliosOptionValueConverter.Format(1.5f, typeof(float)), Is.EqualTo("1.5"));
            Assert.That(HeliosOptionValueConverter.Format(2.25d, typeof(double)), Is.EqualTo("2.25"));
            Assert.That(HeliosOptionValueConverter.Format(3.5m, typeof(decimal)), Is.EqualTo("3.5"));
            Assert.That(HeliosOptionValueConverter.Format(42, typeof(int)), Is.EqualTo("42"));
            Assert.That(HeliosOptionValueConverter.Format(true, typeof(bool)), Is.EqualTo("True"));
            Assert.That(HeliosOptionValueConverter.Format("text", typeof(string)), Is.EqualTo("text"));
            Assert.That(HeliosOptionValueConverter.Format(HeliosLogLevel.Error, typeof(HeliosLogLevel)), Is.EqualTo("Error"));
            Assert.That(HeliosOptionValueConverter.Format(new Vector2(1f, 2.5f), typeof(Vector2)), Is.EqualTo("1,2.5"));
            Assert.That(HeliosOptionValueConverter.Format(new Color(0.5f, 0.25f, 1f, 1f), typeof(Color)), Is.EqualTo("0.5,0.25,1,1"));
        }

        [Test]
        public void ConverterFormatHandlesNullAndMismatchedValues()
        {
            Assert.That(HeliosOptionValueConverter.Format(null, typeof(string)), Is.EqualTo("<null>"));
            Assert.Throws<ArgumentException>(() => HeliosOptionValueConverter.Format("text", typeof(int)));
            Assert.Throws<ArgumentNullException>(() => HeliosOptionValueConverter.Format(1, null));
            Assert.That(HeliosOptionValueConverter.TryFormat("text", typeof(int), out string text), Is.False);
            Assert.That(text, Is.Null);
            Assert.That(HeliosOptionValueConverter.TryFormat(5, typeof(int), out text), Is.True);
            Assert.That(text, Is.EqualTo("5"));
        }

        [Test]
        public void ConverterIntegerAdjustmentClampsToTypeAndRequestedBounds()
        {
            Assert.That(HeliosOptionValueConverter.AdjustInteger((byte)250, typeof(byte), 10m), Is.EqualTo((byte)255));
            Assert.That(HeliosOptionValueConverter.AdjustInteger((byte)5, typeof(byte), -10m), Is.EqualTo((byte)0));
            Assert.That(HeliosOptionValueConverter.AdjustInteger(5, typeof(int), 100m, 0m, 10m), Is.EqualTo(10));
            Assert.That(HeliosOptionValueConverter.AdjustInteger(5, typeof(int), -100m, 0m, 10m), Is.EqualTo(0));
            Assert.That(HeliosOptionValueConverter.AdjustInteger(5, typeof(int), 2m), Is.EqualTo(7));
            Assert.Throws<ArgumentOutOfRangeException>(() => HeliosOptionValueConverter.AdjustInteger(5, typeof(int), 1m, 10m, 0m));
            Assert.Throws<NotSupportedException>(() => HeliosOptionValueConverter.AdjustInteger(1f, typeof(float), 1m));
            Assert.Throws<ArgumentNullException>(() => HeliosOptionValueConverter.AdjustInteger(null, typeof(int), 1m));
        }

        // ---------------------------------------------------------------- widget formatting & graph scaling

        [Test]
        public void WidgetTruncateKeepsShortTextAndAddsEllipsisToLongText()
        {
            Assert.That(HeliosWidgetFactory.Truncate("short", 10), Is.EqualTo("short"));
            Assert.That(HeliosWidgetFactory.Truncate("exactly10!", 10), Is.EqualTo("exactly10!"));
            Assert.That(HeliosWidgetFactory.Truncate("this is a long text", 10), Is.EqualTo("this is..."));
            Assert.That(HeliosWidgetFactory.Truncate("abcdef", 2), Is.EqualTo("..."));
            Assert.That(HeliosWidgetFactory.Truncate(null, 5), Is.Null);
            Assert.That(HeliosWidgetFactory.Truncate(string.Empty, 5), Is.Empty);
        }

        [Test]
        public void WidgetFormatBytesReportsMegabytesOrUnavailable()
        {
            Assert.That(HeliosWidgetFactory.FormatBytes(-1L), Is.EqualTo("Unavailable"));
            Assert.That(HeliosWidgetFactory.FormatBytes(0L), Is.EqualTo(0f.ToString("F1") + " MB"));
            Assert.That(HeliosWidgetFactory.FormatBytes(1024L * 1024L), Is.EqualTo(1f.ToString("F1") + " MB"));
            Assert.That(HeliosWidgetFactory.FormatBytes(5L * 1024L * 1024L + 512L * 1024L), Is.EqualTo(5.5f.ToString("F1") + " MB"));
        }

        [Test]
        public void WidgetFormatValueReportsNumbersOrUnavailable()
        {
            Assert.That(HeliosWidgetFactory.FormatValue(-1L), Is.EqualTo("Unavailable"));
            Assert.That(HeliosWidgetFactory.FormatValue(0L), Is.EqualTo("0"));
            Assert.That(HeliosWidgetFactory.FormatValue(1234L), Is.EqualTo(1234L.ToString()));
        }

        [Test]
        public void TimeSeriesGraphScalesToTheLargestVisibleValue()
        {
            GameObject host = new GameObject("HeliosGraphTest", typeof(RectTransform));
            try
            {
                HeliosTimeSeriesGraph graph = host.AddComponent<HeliosTimeSeriesGraph>();

                Assert.That(graph.CurrentMaxValue, Is.EqualTo(33.33f).Within(0.001f), "Default minimum scale.");

                graph.SetValues(new List<float> { 10f, 20f, 50f }, 10);
                Assert.That(graph.CurrentMaxValue, Is.EqualTo(50f).Within(0.001f));

                graph.SetValues(new List<float> { 90f, 5f, 6f, 7f }, 3);
                Assert.That(graph.CurrentMaxValue, Is.EqualTo(33.33f).Within(0.001f), "Samples older than the window are ignored.");

                graph.SetValues(new List<float> { -40f, -10f }, 5);
                Assert.That(graph.CurrentMaxValue, Is.EqualTo(33.33f).Within(0.001f), "Negative values are clamped to zero.");

                graph.SetValues(null, 5);
                Assert.That(graph.CurrentMaxValue, Is.EqualTo(33.33f).Within(0.001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TimeSeriesGraphConfigureClampsMinimumScaleAndKeepsWindowRules()
        {
            GameObject host = new GameObject("HeliosGraphConfigureTest", typeof(RectTransform));
            try
            {
                HeliosTimeSeriesGraph graph = host.AddComponent<HeliosTimeSeriesGraph>();

                graph.Configure(0f, 16f, 33f, Color.cyan, Color.yellow, Color.red, Color.gray);
                Assert.That(graph.CurrentMaxValue, Is.EqualTo(1f).Within(0.001f), "Minimum scale is clamped to 1.");

                graph.Configure(100f, 16f, 33f, Color.cyan, Color.yellow, Color.red, Color.gray);
                graph.SetValues(new List<float> { 40f, 120f }, 0);
                Assert.That(graph.CurrentMaxValue, Is.EqualTo(120f).Within(0.001f), "A zero window still keeps one sample.");

                graph.SetValues(new List<float> { 150f, 40f }, 0);
                Assert.That(graph.CurrentMaxValue, Is.EqualTo(100f).Within(0.001f), "Only the newest sample remains.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
