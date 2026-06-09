"use strict";

const { spawn } = require("child_process");
const path = require("path");

const server = spawn(process.execPath, [path.join(__dirname, "..", "src", "server.js")], {
  stdio: ["pipe", "pipe", "inherit"],
});

let buffer = "";
let replies = 0;
const timer = setTimeout(() => {
  server.kill();
  throw new Error("MCP smoke test timed out");
}, 8000);

server.stdout.setEncoding("utf8");
server.stdout.on("data", (chunk) => {
  buffer += chunk;
  while (buffer.includes("\n")) {
    const index = buffer.indexOf("\n");
    const line = buffer.slice(0, index).trim();
    buffer = buffer.slice(index + 1);
    if (!line) continue;
    const message = JSON.parse(line);
    if (message.id === 1 && message.result?.serverInfo?.name === "multisim-mcp") replies += 1;
    if (message.id === 2 && Array.isArray(message.result?.tools) && message.result.tools.length >= 8) replies += 1;
    if (replies === 2) {
      clearTimeout(timer);
      server.kill();
      console.log("MCP protocol smoke test passed");
    }
  }
});

server.stdin.write(
  JSON.stringify({
    jsonrpc: "2.0",
    id: 1,
    method: "initialize",
    params: { protocolVersion: "2025-03-26", capabilities: {}, clientInfo: { name: "test", version: "1" } },
  }) + "\n",
);
server.stdin.write(JSON.stringify({ jsonrpc: "2.0", id: 2, method: "tools/list", params: {} }) + "\n");

