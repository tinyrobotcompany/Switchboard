// Writes the Homebrew recipe for a Switchboard release (Simon, 2026-12-08: install with Homebrew; ADR-0009: on Linux
// too). The release workflow runs it with the version and the four package checksums and commits the result to
// tinyrobotcompany/homebrew-tap.
//   node .github/scripts/homebrew-formula.mjs <version> <macos-arm64-sha256> <macos-x64-sha256> <linux-arm64-sha256> <linux-x64-sha256>
import { fileURLToPath } from 'node:url';

const RELEASES = 'https://github.com/tinyrobotcompany/Switchboard/releases/download';
const USAGE = 'usage: node .github/scripts/homebrew-formula.mjs <version> <macos-arm64-sha256> <macos-x64-sha256> <linux-arm64-sha256> <linux-x64-sha256>';

/** The recipe; the values are checked first, so nothing but a version and four checksums reaches the Ruby. */
export function formula({ version, macosArm64, macosX64, linuxArm64, linuxX64 }) {
  if (!/^\d+\.\d+\.\d+$/.test(version)) throw new Error(`Not a release version: ${version}`);
  for (const sha of [macosArm64, macosX64, linuxArm64, linuxX64]) {
    if (!/^[0-9a-f]{64}$/.test(sha ?? '')) throw new Error(`Not a sha256 checksum: ${sha}`);
  }

  const download = (name, sha) => `      url "${RELEASES}/v${version}/switchboard-${version}-${name}.tar.gz"
      sha256 "${sha}"`;
  return `# Written by Switchboard's release workflow for v${version}; do not edit by hand.
class Switchboard < Formula
  desc "Local dashboard for your Claude Code and Codex sessions"
  homepage "https://github.com/tinyrobotcompany/Switchboard"
  version "${version}"
  license "Apache-2.0"

  depends_on "tmux"

  on_macos do
    on_arm do
${download('macos-arm64', macosArm64)}
    end
    on_intel do
${download('macos-x64', macosX64)}
    end
  end

  on_linux do
    on_arm do
${download('linux-arm64', linuxArm64)}
    end
    on_intel do
${download('linux-x64', linuxX64)}
    end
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
  const [version, macosArm64, macosX64, linuxArm64, linuxX64] = process.argv.slice(2);
  if (!version || !macosArm64 || !macosX64 || !linuxArm64 || !linuxX64) {
    console.error(USAGE);
    process.exit(2);
  }

  process.stdout.write(formula({ version, macosArm64, macosX64, linuxArm64, linuxX64 }));
}
