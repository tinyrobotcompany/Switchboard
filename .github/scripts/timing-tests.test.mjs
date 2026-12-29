// TT1, TT5, TT6 (docs/rules/TT-timing-tests.md): timing tests carry the Performance trait, and only they do; waits for
// something that does happen allow at least 30 s; statements are read whole, member by member.
import assert from 'node:assert/strict';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { assertsWallClock, backendTestFiles, testsIn, timingProblems } from './timing-tests-core.mjs';

const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const TRAIT = '[Trait("Category", "Performance")]';

const cases = [
  ['TT1 a Stopwatch limit without the trait', `
    [Fact]
    public async Task Fast() { Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), "slow"); }`, ['Fast asserts']],
  ['TT1 a percentile limit without the trait', `
    [Fact]
    public async Task P95() { Assert.True(p95 < TimeSpan.FromSeconds(1), $"p95 {p95}"); }`, ['P95 asserts']],
  ['TT1 the trait on the method', `
    [Fact]
    ${TRAIT}
    public async Task Fast() { Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), "slow"); }`, []],
  ['TT1 the trait above [Fact]', `
    ${TRAIT}
    [Fact]
    public void Fast() { Assert.True(timer.Elapsed < Limit); }`, []],
  ['TT1 the trait on the class', `
    ${TRAIT}
    public sealed class Speed
    {
        [Fact]
        public async Task Fast() { Assert.True(clock.Elapsed < Limit); }
    }`, []],
  ['TT1 a behaviour test marked Performance', `
    [Fact]
    ${TRAIT}
    public async Task Behaviour() { Assert.Equal(1, 1); }`, ['Behaviour is marked Performance']],
  ['TT1 waiting up to a deadline is not a timing assertion', `
    [Fact]
    public async Task Waits() { while (deadline.Elapsed < TimeSpan.FromSeconds(30)) { } Assert.Equal(1, 1); }`, []],
  ['TT1 a helper method is not a test', `
    private static async Task Helper() { Assert.True(clock.Elapsed < Limit); }`, []],
  ['TT1 the class trait ends with its class', `
    ${TRAIT}
    public sealed class Speed
    {
        [Fact]
        public void Fast() { Assert.True(clock.Elapsed < Limit); }
    }
    public sealed class Other
    {
        [Fact]
        public void Slow() { Assert.True(clock.Elapsed < Limit); }
    }`, ['Slow asserts']],
  ['TT6 ElapsedMilliseconds counts', `
    [Fact]
    public void Ms() { Assert.True(sw.ElapsedMilliseconds < 100); }`, ['Ms asserts']],
  ['TT6 a reversed comparison counts', `
    [Fact]
    public void Reversed() { Assert.True(Limit > clock.Elapsed); }`, ['Reversed asserts']],
  ['TT6 Assert.False counts', `
    [Fact]
    public void Negated() { Assert.False(clock.Elapsed > Limit); }`, ['Negated asserts']],
  ['TT6 Assert.InRange counts', `
    [Fact]
    public void Range() { Assert.InRange(elapsed, TimeSpan.Zero, Limit); }`, ['Range asserts']],
  ['TT6 an assertion split over lines counts', `
    [Fact]
    public void Split()
    {
        Assert.True(
            clock.Elapsed < Limit,
            "slow");
    }`, ['Split asserts']],
  ['TT6 a helper after a test is not part of it', `
    [Fact]
    public void Behaviour() { Assert.Equal(1, 1); }

    private static void AssertFast() { Assert.True(clock.Elapsed < Limit); }`, []],
  ['TT6 a Performance test whose helper comes first', `
    private static void Measure() { }

    [Fact]
    ${TRAIT}
    public void Fast() { Assert.True(clock.Elapsed < Limit); }`, []],
  ['TT5 a short WaitAsync', `
    [Fact]
    public async Task W() { await done.Task.WaitAsync(TimeSpan.FromSeconds(5)); }`, ['W waits 5 s (WaitAsync)']],
  ['TT5 a short Wait', `
    [Fact]
    public void E() { Assert.True(reading.Wait(TimeSpan.FromMilliseconds(500))); }`, ['E waits 0.5 s (Wait)']],
  ['TT5 a short CancellationTokenSource', `
    [Fact]
    public async Task C() { using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5)); }`, ['C waits 5 s (CancellationTokenSource)']],
  ['TT5 a short NextAsync', `
    [Fact]
    public async Task N() { await stream.NextAsync(TimeSpan.FromSeconds(3)); }`, ['N waits 3 s (NextAsync)']],
  ['TT5 a short WaitForRawAsync split over lines', `
    [Fact]
    public async Task R()
    {
        await sink.WaitForRawAsync(
            raw, TimeSpan.FromSeconds(5));
    }`, ['R waits 5 s (WaitFor)']],
  ['TT5 a short Patience', `
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);`, ['Patience waits 5 s (Patience)']],
  ['TT5 a short default', `
    public async Task<int> Next(TimeSpan? timeout = null) { using var l = Make(timeout ?? TimeSpan.FromSeconds(5)); }`, ['Next waits 5 s']],
  ['TT5 a short deadline loop', `
    private static async Task Until() { while (deadline.Elapsed < TimeSpan.FromSeconds(5)) { } }`, ['Until waits 5 s (deadline)']],
  ['TT5 waits of 30 s or a minute are fine', `
    [Fact]
    public async Task Long() { await done.Task.WaitAsync(TimeSpan.FromSeconds(30)); await other.WaitAsync(TimeSpan.FromMinutes(1)); }`, []],
  ['TT5 a check that nothing happens keeps its short time', `
    [Fact]
    public async Task Quiet() { Assert.True(await stream.StaysQuietAsync(TimeSpan.FromSeconds(1))); }`, []],
  ['TT5 a Performance test keeps its own waits', `
    [Fact]
    ${TRAIT}
    public async Task P() { await sink.WaitForRawAsync(raw, TimeSpan.FromSeconds(10)); Assert.True(p95 < Limit); }`, []],
];

for (const [name, source, expected] of cases) {
  test(name, () => {
    const problems = timingProblems({ 'X.Tests/A.cs': source });
    assert.equal(problems.length, expected.length, problems.join('\n'));
    expected.forEach((start, i) => assert.ok(problems[i].includes(start), problems[i]));
  });
}

test('TT1 a wall-clock assertion is a limit on a measured time', () => {
  assert.ok(assertsWallClock('Assert.True(clock.Elapsed < Freshness, $"took {clock.Elapsed}");'));
  assert.ok(!assertsWallClock('Assert.Equal(TimeSpan.Zero, clock.Elapsed);'));
  assert.ok(!assertsWallClock('if (deadline.Elapsed > limit) throw'));
  assert.ok(!assertsWallClock('Assert.True(cReading.Wait(TimeSpan.FromSeconds(30)))'));
});

test('TT1 TT5 every backend test file keeps the rules', () => {
  const files = backendTestFiles(ROOT);
  assert.ok(Object.keys(files).length > 50, 'the backend test files were found');
  assert.ok(Object.values(files).some((source) => testsIn(source).some((t) => t.performance)), 'some test is Performance');
  assert.deepEqual(timingProblems(files), []);
});
