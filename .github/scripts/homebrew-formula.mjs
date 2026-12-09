// Writes the Homebrew recipe for a Switchboard release (Simon, 2026-12-08: install with Homebrew). The release workflow
// runs it with the version and the two package checksums and commits the result to tinyrobotcompany/homebrew-tap.
//   node .github/scripts/homebrew-formula.mjs <version> <arm64-sha256> <x64-sha256>
import { fileURLToPath } from 'node:url';

const RELEASES = 'https://github.com/tinyrobotcompany/Switchboard/releases/download';

/** The recipe; the values are checked first, so nothing but a version and two checksums reaches the Ruby. */
export function formula({ version, arm64Sha256, x64Sha256 }) {
  if (!/^\d+\.\d+\.\d+$/.test(version)) throw new Error(`Not a release version: ${version}`);
  for (const sha of [arm64Sha256, x64Sha256]) {
    if (!/^[0-9a-f]{64}$/.test(sha)) throw new Error(`Not a sha256 checksum: ${sha}`);
  }

  const download = (chip) => `${RELEASES}/v${version}/switchboard-${version}-macos-${chip}.tar.gz`;
  return `# Written by Switchboard's release workflow for v${version}; do not edit by hand.
class Switchboard < Formula
  desc "Local dashboard for your Claude Code and Codex sessions"
  homepage "https://github.com/tinyrobotcompany/Switchboard"
  version "${version}"
  license "Apache-2.0"

  depends_on :macos
  depends_on "tmux"

  on_arm do
    url "${download('arm64')}"
    sha256 "${arm64Sha256}"
  end

  on_intel do
    url "${download('x64')}"
    sha256 "${x64Sha256}"
  end

  def install
    # The archive's root holds bin/, libexec/ and share/ (scripts/package.sh).
    libexec.install "bin", "libexec", "share"
    # write_exec_script puts a launcher named after its target inside the folder it is called on: bin/switchboard.
    bin.write_exec_script libexec/"bin/switchboard"
  end

  test do
    assert_match version.to_s, shell_output("#{bin}/switchboard --version")
  end
end
`;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [version, arm64Sha256, x64Sha256] = process.argv.slice(2);
  if (!version || !arm64Sha256 || !x64Sha256) {
    console.error('usage: node .github/scripts/homebrew-formula.mjs <version> <arm64-sha256> <x64-sha256>');
    process.exit(2);
  }

  process.stdout.write(formula({ version, arm64Sha256, x64Sha256 }));
}
