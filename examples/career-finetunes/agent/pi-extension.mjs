import { spawn } from "node:child_process";
import { readFileSync } from "node:fs";
import { Type } from "@sinclair/typebox";

export default function (pi) {
  const spec = JSON.parse(readFileSync(process.env.STEVEBENCH_PI_TOOLS, "utf8"));
  for (const tool of spec.tools) {
    const properties = {};
    for (const [key, value] of Object.entries(tool.inputSchema.properties)) {
      const type = value.type === "integer" ? Type.Integer() : Type.String();
      properties[key] = tool.inputSchema.required.includes(key) ? type : Type.Optional(type);
    }
    pi.registerTool({
      name: "work_" + tool.name, label: tool.name, description: tool.description,
      parameters: Type.Object(properties),
      async execute(_id, args, signal) {
        const result = await new Promise((resolve, reject) => {
          const p = spawn(spec.python, ["-I", "-B", spec.worker, "one", spec.workspace, spec.audit, tool.name],
            {stdio: ["pipe", "pipe", "pipe"], windowsHide: true, signal});
          let out = "", err = "";
          p.stdout.setEncoding("utf8").on("data", part => out += part);
          p.stderr.setEncoding("utf8").on("data", part => err += part);
          p.on("error", reject);
          p.on("close", code => {
            if (code !== 0) return reject(new Error(err || "Workspace tool exited " + code));
            try { resolve(JSON.parse(out)); } catch (error) { reject(error); }
          });
          p.stdin.end(JSON.stringify(args));
        });
        if (result.isError) throw new Error(result.content[0].text);
        return {content: result.content, details: {}};
      }
    });
  }
}
