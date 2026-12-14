// The Marketplace rejects semver pre-release tags, so the channels are kept apart
// by the parity of the minor: stable even, pre-release the next odd one. The
// pre-release patch is the commit count: GITHUB_RUN_NUMBER restarts when a
// workflow is renamed and would collide with published numbers.

import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

export interface Version {
  major: number;
  minor: number;
  patch: number;
}

export type Lane = "stable" | "prerelease";

const extensionDir = path.join(path.dirname(fileURLToPath(import.meta.url)), "..");
const repoRoot = path.join(extensionDir, "..");

function die(message: string, code = 1): never {
  console.error(`publish-version: ${message}`);
  process.exit(code);
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

export const isLane = (mode: string | undefined): mode is Lane => mode === "stable" || mode === "prerelease";

export function parseVersion(text: string): Version | undefined {
  const m = /^(\d+)\.(\d+)\.(\d+)$/.exec(text.trim());
  return m ? { major: Number(m[1]), minor: Number(m[2]), patch: Number(m[3]) } : undefined;
}

export const formatVersion = (v: Version): string => `${v.major}.${v.minor}.${v.patch}`;

export function compareVersions(a: Version, b: Version): number {
  return Math.sign(a.major - b.major || a.minor - b.minor || a.patch - b.patch);
}

const highestOf = (versions: readonly Version[]): Version | undefined =>
  versions.reduce<Version | undefined>(
    (max, v) => (max === undefined || compareVersions(v, max) > 0 ? v : max),
    undefined
  );

const parseAll = (texts: readonly string[]): Version[] =>
  texts.map((t) => parseVersion(t.replace(/^v/, ""))).filter((v) => v !== undefined);

export function laneError(stable: Version): string | undefined {
  if (stable.minor % 2 === 0) {
    return undefined;
  }
  return (
    `extension/package.json is ${formatVersion(stable)}, whose minor is odd.\n` +
    "  Stable releases live on even minors, odd minors belong to the pre-release channel.\n" +
    "  Cut an even-minor release before publishing either lane."
  );
}

export const prereleaseVersion = (stable: Version, build: number): Version => ({
  major: stable.major,
  minor: stable.minor + 1,
  patch: build,
});

export function publishBlocker(target: Version, published: readonly string[]): string | undefined {
  const wanted = formatVersion(target);
  if (published.some((p) => p.trim() === wanted)) {
    return `${wanted} is already published, and Marketplace versions are permanent.`;
  }
  const highest = highestOf(
    parseAll(published).filter((v) => v.major === target.major && v.minor === target.minor)
  );
  if (highest !== undefined && compareVersions(target, highest) <= 0) {
    return `${wanted} is not above ${formatVersion(highest)}, the highest published ${target.major}.${target.minor}.x.`;
  }
  return undefined;
}

export function tagBlocker(target: Version, tags: readonly string[]): string | undefined {
  const highest = highestOf(parseAll(tags).filter((v) => compareVersions(v, target) > 0));
  return highest === undefined
    ? undefined
    : `${formatVersion(target)} is behind v${formatVersion(highest)}, already tagged here.`;
}

function git(...args: string[]): string {
  return execFileSync("git", args, { cwd: repoRoot, encoding: "utf8" });
}

function readManifest(): { id: string; version: Version } {
  const pkg: unknown = JSON.parse(readFileSync(path.join(extensionDir, "package.json"), "utf8"));
  if (!isRecord(pkg) || typeof pkg.version !== "string" || typeof pkg.publisher !== "string" || typeof pkg.name !== "string") {
    return die("extension/package.json has no string version, publisher and name");
  }
  const version = parseVersion(pkg.version);
  if (version === undefined) {
    return die(`extension/package.json version "${pkg.version}" is not major.minor.patch`);
  }
  return { id: `${pkg.publisher}.${pkg.name}`, version };
}

function commitCount(): number {
  const n = Number(git("rev-list", "--count", "HEAD").trim());
  if (!Number.isInteger(n) || n <= 0) {
    return die("could not read a commit count from git");
  }
  return n;
}

function vsceShow(id: string): string {
  const vsce = path.join(extensionDir, "node_modules", "@vscode", "vsce", "vsce");
  try {
    return execFileSync(process.execPath, [vsce, "show", id, "--json"], {
      cwd: extensionDir,
      encoding: "utf8",
      stdio: ["ignore", "pipe", "pipe"],
      maxBuffer: 16 * 1024 * 1024,
    });
  } catch (e) {
    const reason = e instanceof Error ? e.message : String(e);
    return die(`could not read the published versions of ${id} (${reason}), refusing to publish`);
  }
}

// Fails closed: a version that is already published or lower cannot be ruled out
// without the Marketplace's answer, and a publish cannot be taken back.
function publishedVersions(id: string): string[] {
  const shown: unknown = JSON.parse(vsceShow(id));
  if (!isRecord(shown) || !Array.isArray(shown.versions)) {
    return die(`unexpected \`vsce show ${id} --json\` output (no versions array)`);
  }
  return shown.versions.flatMap((v: unknown) => (isRecord(v) && typeof v.version === "string" ? [v.version] : []));
}

function usage(): never {
  return die(
    [
      "usage: node scripts/publish-version.mts <mode> [tag]",
      "",
      "  prerelease        print the next pre-release version (odd minor, commit count as patch)",
      "  stable <vX.Y.Z>   print the stable version, checking the tag matches package.json",
    ].join("\n"),
    2
  );
}

function stableVersion(stable: Version, tag: string | undefined): Version {
  if (tag === undefined) {
    return usage();
  }
  if (tag !== `v${formatVersion(stable)}`) {
    return die(`tag ${tag} does not match extension/package.json (expected v${formatVersion(stable)})`);
  }
  const behind = tagBlocker(stable, git("tag", "--list", "v*").split("\n").filter(Boolean));
  if (behind !== undefined) {
    return die(behind);
  }
  return stable;
}

function main(mode: string | undefined, tag: string | undefined): void {
  if (!isLane(mode)) {
    usage();
  }
  const { id, version: stable } = readManifest();
  const parity = laneError(stable);
  if (parity !== undefined) {
    die(parity);
  }
  const wanted = mode === "prerelease" ? prereleaseVersion(stable, commitCount()) : stableVersion(stable, tag);
  const blocker = publishBlocker(wanted, publishedVersions(id));
  if (blocker !== undefined) {
    die(blocker);
  }
  console.error(`publish-version: ${mode} -> ${formatVersion(wanted)} (${id})`);
  console.log(formatVersion(wanted));
}

if (process.argv[1] !== undefined && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main(process.argv[2], process.argv[3]);
}
