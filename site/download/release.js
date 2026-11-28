"use strict";

async function showRelease() {
  const response = await fetch("./release.json", { cache: "no-cache" });
  if (!response.ok) return;
  const { version, size } = await response.json();
  if (typeof version !== "string" || !/^\d+\.\d+\.\d+$/.test(version) ||
      !Number.isSafeInteger(size) || size <= 0) return;

  const release = "https://github.com/memoedu/KnowledgeClipper/releases";
  const tag = "windows-v" + version;
  const asset = release + "/download/" + tag + "/KnowledgeClipper-win-Setup";
  const download = document.getElementById("download");
  download.href = asset + ".exe";
  download.textContent = "下载 Windows 版";
  document.getElementById("release-meta").textContent =
    "Windows 10 / 11 · x64 · " + version + " · " + Math.ceil(size / 1048576) + " MB";
  document.getElementById("changes").href = release + "/tag/" + tag;
  const checksum = document.getElementById("checksum");
  checksum.href = asset + ".sha256";
  checksum.hidden = false;
}

showRelease().catch(() => {});
