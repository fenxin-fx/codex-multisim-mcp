"use strict";

const { spawn } = require("child_process");
const path = require("path");

const ROOT = path.resolve(__dirname, "..");
const CLI = path.join(ROOT, "bin", "multisim-cli.exe");

const tools = [
  {
    name: "multisim_status",
    description: "Check whether NI Multisim is installed/running and report its main window.",
    inputSchema: { type: "object", properties: {}, additionalProperties: false },
    annotations: { readOnlyHint: true, openWorldHint: false },
  },
  {
    name: "multisim_launch",
    description: "Launch NI Multisim, optionally opening an existing design file.",
    inputSchema: {
      type: "object",
      properties: {
        file: { type: "string", description: "Optional absolute path to a Multisim design." },
      },
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, idempotentHint: true, openWorldHint: false },
  },
  {
    name: "multisim_new_design",
    description: "Create a new blank Multisim design using the active Multisim window.",
    inputSchema: { type: "object", properties: {}, additionalProperties: false },
    annotations: { readOnlyHint: false, idempotentHint: false, openWorldHint: false },
  },
  {
    name: "multisim_place_component",
    description:
      "Search the Multisim master database for a component and place it at window-relative canvas coordinates. Coordinates refer to the Multisim main window screenshot.",
    inputSchema: {
      type: "object",
      properties: {
        component: {
          type: "string",
          description: "Database component name, for example 74LS00, 555_VIRTUAL, LED-RED, or RESISTOR.",
        },
        x: { type: "integer", minimum: 130, description: "Window-relative canvas X coordinate." },
        y: { type: "integer", minimum: 100, description: "Window-relative canvas Y coordinate." },
        rotation: {
          type: "integer",
          enum: [0, 90, 180, 270],
          default: 0,
          description: "Clockwise rotation before placement.",
        },
      },
      required: ["component", "x", "y"],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, idempotentHint: false, openWorldHint: false },
  },
  {
    name: "multisim_wire",
    description:
      "Draw a wire between two pin coordinates. Optional via points create a deterministic orthogonal route.",
    inputSchema: {
      type: "object",
      properties: {
        from_x: { type: "integer" },
        from_y: { type: "integer" },
        to_x: { type: "integer" },
        to_y: { type: "integer" },
        via: {
          type: "array",
          description: "Optional intermediate window-relative points.",
          items: {
            type: "object",
            properties: {
              x: { type: "integer" },
              y: { type: "integer" },
            },
            required: ["x", "y"],
            additionalProperties: false,
          },
        },
      },
      required: ["from_x", "from_y", "to_x", "to_y"],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, idempotentHint: false, openWorldHint: false },
  },
  {
    name: "multisim_auto_route",
    description:
      "Draw a Manhattan-style wire with one bend, choosing horizontal-first or vertical-first routing.",
    inputSchema: {
      type: "object",
      properties: {
        from_x: { type: "integer" },
        from_y: { type: "integer" },
        to_x: { type: "integer" },
        to_y: { type: "integer" },
        direction: {
          type: "string",
          enum: ["horizontal-first", "vertical-first"],
          default: "horizontal-first",
        },
      },
      required: ["from_x", "from_y", "to_x", "to_y"],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, idempotentHint: false, openWorldHint: false },
  },
  {
    name: "multisim_save_design",
    description: "Save the active design. With path, uses Save As and writes to that absolute path.",
    inputSchema: {
      type: "object",
      properties: {
        path: { type: "string", description: "Optional absolute .ms14 output path." },
      },
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, idempotentHint: true, openWorldHint: false },
  },
  {
    name: "multisim_screenshot",
    description: "Capture the Multisim window to a PNG file and return its absolute path.",
    inputSchema: {
      type: "object",
      properties: {
        path: { type: "string", description: "Absolute output PNG path." },
      },
      required: ["path"],
      additionalProperties: false,
    },
    annotations: { readOnlyHint: false, idempotentHint: true, openWorldHint: false },
  },
  {
    name: "multisim_inspect_controls",
    description:
      "Inspect Multisim native windows and child controls. Use this to calibrate a different Multisim language/version.",
    inputSchema: { type: "object", properties: {}, additionalProperties: false },
    annotations: { readOnlyHint: true, openWorldHint: false },
  },
];

function runCli(args, timeoutMs = 30000) {
  return new Promise((resolve, reject) => {
    const child = spawn(CLI, args.map(String), {
      cwd: ROOT,
      windowsHide: true,
      stdio: ["ignore", "pipe", "pipe"],
    });
    let stdout = "";
    let stderr = "";
    const timer = setTimeout(() => {
      child.kill();
      reject(new Error(`multisim-cli timed out after ${timeoutMs} ms`));
    }, timeoutMs);
    child.stdout.on("data", (chunk) => (stdout += chunk.toString("utf8")));
    child.stderr.on("data", (chunk) => (stderr += chunk.toString("utf8")));
    child.on("error", (error) => {
      clearTimeout(timer);
      reject(error);
    });
    child.on("close", (code) => {
      clearTimeout(timer);
      const text = stdout.trim();
      if (code !== 0) {
        reject(new Error(stderr.trim() || text || `multisim-cli exited with code ${code}`));
        return;
      }
      try {
        resolve(text ? JSON.parse(text) : { ok: true });
      } catch {
        resolve({ ok: true, output: text });
      }
    });
  });
}

function argsForTool(name, input) {
  switch (name) {
    case "multisim_status":
      return ["status"];
    case "multisim_launch":
      return input.file ? ["launch", "--file", input.file] : ["launch"];
    case "multisim_new_design":
      return ["new"];
    case "multisim_place_component":
      return [
        "place",
        "--component",
        input.component,
        "--x",
        input.x,
        "--y",
        input.y,
        "--rotation",
        input.rotation || 0,
      ];
    case "multisim_wire": {
      const args = [
        "wire",
        "--from-x",
        input.from_x,
        "--from-y",
        input.from_y,
        "--to-x",
        input.to_x,
        "--to-y",
        input.to_y,
      ];
      for (const point of input.via || []) args.push("--via", `${point.x},${point.y}`);
      return args;
    }
    case "multisim_auto_route":
      return [
        "route",
        "--from-x",
        input.from_x,
        "--from-y",
        input.from_y,
        "--to-x",
        input.to_x,
        "--to-y",
        input.to_y,
        "--direction",
        input.direction || "horizontal-first",
      ];
    case "multisim_save_design":
      return input.path ? ["save", "--path", input.path] : ["save"];
    case "multisim_screenshot":
      return ["screenshot", "--out", input.path];
    case "multisim_inspect_controls":
      return ["controls"];
    default:
      throw new Error(`Unknown tool: ${name}`);
  }
}

async function callTool(name, input) {
  const timeout = name === "multisim_launch" ? 45000 : 30000;
  const result = await runCli(argsForTool(name, input || {}), timeout);
  return {
    content: [{ type: "text", text: JSON.stringify(result, null, 2) }],
    structuredContent: result,
  };
}

function send(message) {
  process.stdout.write(`${JSON.stringify(message)}\n`);
}

async function handle(message) {
  if (message.method === "initialize") {
    send({
      jsonrpc: "2.0",
      id: message.id,
      result: {
        protocolVersion: message.params?.protocolVersion || "2025-03-26",
        capabilities: { tools: { listChanged: false } },
        serverInfo: { name: "multisim-mcp", version: "1.0.0" },
        instructions:
          "Use multisim_status first. Place components before wiring. Coordinates are relative to the Multisim main window; use multisim_screenshot to verify geometry. Prefer multisim_auto_route for tidy wires. Save after meaningful batches.",
      },
    });
    return;
  }
  if (message.method === "tools/list") {
    send({ jsonrpc: "2.0", id: message.id, result: { tools } });
    return;
  }
  if (message.method === "tools/call") {
    try {
      const result = await callTool(message.params.name, message.params.arguments || {});
      send({ jsonrpc: "2.0", id: message.id, result });
    } catch (error) {
      send({
        jsonrpc: "2.0",
        id: message.id,
        result: {
          isError: true,
          content: [{ type: "text", text: error.message || String(error) }],
        },
      });
    }
    return;
  }
  if (message.id !== undefined) {
    send({
      jsonrpc: "2.0",
      id: message.id,
      error: { code: -32601, message: `Method not found: ${message.method}` },
    });
  }
}

let buffer = "";
process.stdin.setEncoding("utf8");
process.stdin.on("data", (chunk) => {
  buffer += chunk;
  while (true) {
    const index = buffer.indexOf("\n");
    if (index < 0) break;
    const line = buffer.slice(0, index).trim();
    buffer = buffer.slice(index + 1);
    if (!line) continue;
    try {
      const message = JSON.parse(line);
      Promise.resolve(handle(message)).catch((error) => {
        if (message.id !== undefined) {
          send({
            jsonrpc: "2.0",
            id: message.id,
            error: { code: -32603, message: error.message || String(error) },
          });
        }
      });
    } catch (error) {
      send({
        jsonrpc: "2.0",
        id: null,
        error: { code: -32700, message: `Parse error: ${error.message}` },
      });
    }
  }
});

process.stdin.on("end", () => process.exit(0));
