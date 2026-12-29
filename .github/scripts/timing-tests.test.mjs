// TT1 (docs/rules/TT-timing-tests.md): timing tests carry the Performance trait, and only they do.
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
    public async Task Waits() { while (deadline.Elapsed < TimeSpan.FromSeconds(5)) { } Assert.Equal(1, 1); }`, []],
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
  assert.ok(!assertsWallClock('if (deadline.Elapsed > limit) throw;'));
});

test('TT1 every backend test file keeps the rule', () => {
  const files = backendTestFiles(ROOT);
  assert.ok(Object.keys(files).length > 50, 'the backend test files were found');
  assert.ok(Object.values(files).some((source) => testsIn(source).some((t) => t.performance)), 'some test is Performance');
  assert.deepEqual(timingProblems(files), []);
});
