import { spawnSync } from "node:child_process";
import { rmSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

import {
  assertRegisteredVersionFiles,
  assertVersionConsistency,
  readVersionFiles,
} from "./release-version.mjs";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
const publishDir = ".artifacts/publish";
const releasesDir = ".artifacts/releases";

export const PROJECT_FILE = "src/easyTodo.App/easyTodo.App.csproj";
export const ICON_FILE = "src/easyTodo.App/Assets/app.ico";

export function normalizeRepositoryUrl(value) {
  if (!value) return "";
  let url = value.trim();
  const scp = /^git@([^:]+):(.+)$/.exec(url);
  if (scp) {
    url = `https://${scp[1]}/${scp[2]}`;
  } else if (url.startsWith("ssh://git@")) {
    url = `https://${url.slice("ssh://git@".length)}`;
  }
  if (url.startsWith("http://")) url = `https://${url.slice("http://".length)}`;
  return url.replace(/\.git$/, "").replace(/\/$/, "");
}

export function buildPublishArgs(version, repositoryUrl, outputDir = publishDir) {
  const args = [
    "publish",
    PROJECT_FILE,
    "-c",
    "Release",
    "-r",
    "win-x64",
    "--self-contained",
    "true",
    `-p:Version=${version}`,
  ];
  if (repositoryUrl) args.push(`-p:RepositoryUrl=${repositoryUrl}`);
  args.push("-o", outputDir);
  return args;
}

export function buildPackArgs(version, packDir = publishDir, outputDir = releasesDir) {
  return [
    "pack",
    "--packId",
    "easyTodo",
    "--packVersion",
    version,
    "--packDir",
    packDir,
    "--outputDir",
    outputDir,
    "--channel",
    "win",
    "--runtime",
    "win-x64",
    "--mainExe",
    "easyTodo.App.exe",
    "--packTitle",
    "easyTodo",
    "--packAuthors",
    "easyTodo",
    "--icon",
    ICON_FILE,
  ];
}

function parseArgs(args) {
  const options = { repositoryUrl: null };
  for (let index = 0; index < args.length; index += 1) {
    const arg = args[index];
    if (arg === "--help" || arg === "-h") {
      options.help = true;
    } else if (arg === "--repository-url") {
      const value = args[index + 1];
      if (!value || value.startsWith("--")) throw new Error("--repository-url 需要一个地址");
      options.repositoryUrl = value;
      index += 1;
    } else if (arg.startsWith("--")) {
      throw new Error(`未知参数：${arg}`);
    } else {
      throw new Error(`未知参数：${arg}`);
    }
  }
  return options;
}

function run(command, args) {
  const result = spawnSync(command, args, {
    cwd: root,
    stdio: "inherit",
    encoding: "utf8",
  });
  if (result.error) throw new Error(`无法执行 ${command}：${result.error.message}`);
  if (result.status !== 0) throw new Error(`${command} 退出码 ${result.status}`);
}

function readRepositoryUrl(explicitUrl) {
  if (explicitUrl) return normalizeRepositoryUrl(explicitUrl);
  const result = spawnSync("git", ["remote", "get-url", "origin"], {
    cwd: root,
    encoding: "utf8",
    stdio: ["ignore", "pipe", "ignore"],
  });
  if (result.status !== 0) return "";
  return normalizeRepositoryUrl(result.stdout.trim());
}

function printHelp() {
  console.log(`用法：node scripts/package-windows.mjs [--repository-url <url>]

按 src/easyTodo.App/easyTodo.App.csproj 的当前版本生成 Windows 安装包。
输出目录：.artifacts/releases

--repository-url  覆盖构建元数据中的 GitHub 仓库地址；默认读取 git remote origin。`);
}

export function main(args = process.argv.slice(2)) {
  const options = parseArgs(args);
  if (options.help) {
    printHelp();
    return;
  }

  assertRegisteredVersionFiles(root);
  const version = assertVersionConsistency(readVersionFiles(root));
  const repositoryUrl = readRepositoryUrl(options.repositoryUrl);
  if (!repositoryUrl) {
    console.warn("未找到 Git 远端，RepositoryUrl 留空；本地安装包的更新检查不可用。");
  }

  rmSync(resolve(root, publishDir), { recursive: true, force: true });
  rmSync(resolve(root, releasesDir), { recursive: true, force: true });

  console.log(`准备生成 easyTodo ${version} Windows 安装包`);
  run("dotnet", ["tool", "restore"]);
  run("dotnet", buildPublishArgs(version, repositoryUrl));
  run("dotnet", ["tool", "run", "vpk", ...buildPackArgs(version)]);
  console.log(`安装包目录：${resolve(root, releasesDir)}`);
}

const isMain = process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isMain) {
  try {
    main();
  } catch (error) {
    process.stderr.write(`${error.message}\n`);
    process.exitCode = 1;
  }
}