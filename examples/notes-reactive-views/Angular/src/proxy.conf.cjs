const origin = process.env.RAX_WEBUI_ORIGIN;
if (!origin) throw new Error("Set RAX_WEBUI_ORIGIN to the Notes backend URL before ng serve.");

const devOrigin = process.env.RAX_DEV_ORIGIN;

module.exports = {
  "/webui.js": { target: origin, changeOrigin: true },
  ...(devOrigin ? { "/__rax_dev/**": { target: devOrigin, changeOrigin: true } } : {}),
};
