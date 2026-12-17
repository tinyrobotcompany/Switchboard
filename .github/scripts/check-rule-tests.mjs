// Every rule in docs/rules/ has a test that names it (docs/rules/RT-rule-tests.md). Always checks the current folder:
// no condition here can skip the check (RT19).
//   node .github/scripts/check-rule-tests.mjs     exits 1 on any problem, 0 otherwise
import { checkRuleTests } from './check-rule-tests-core.mjs';

const problems = checkRuleTests(process.cwd());
if (problems.length > 0) {
  console.error('Every rule in docs/rules/ needs a test that names its ID (docs/rules/README.md):');
  for (const problem of problems) console.error(`  ${problem}`);
  process.exit(1);
}
