const { spawn } = require('child_process');
const fs = require('fs');
const net = require('net');
const os = require('os');
const path = require('path');
const vscode = require('vscode');

const tabCommands = ['vscodeTabs.nextTab', 'vscodeTabs.previousTab'];

const requiredSettings = [
  { section: 'window', name: 'menuBarVisibility', accepts: (value) => value === 'compact', fix: () => 'compact' },
  { section: 'window', name: 'commandCenter', accepts: (value) => value === false, fix: () => false },
  {
    section: 'window',
    name: 'title',
    accepts: (value) => typeof value === 'string' && value.includes('${rootPath}'),
    fix: () => '${dirty}${activeEditorShort}${separator}${rootPath}',
  },
  {
    section: 'terminal.integrated',
    name: 'commandsToSkipShell',
    accepts: (value) => tabCommands.every((command) => value.includes(command)),
    fix: (value = []) => [...value, ...tabCommands.filter((command) => !value.includes(command))],
  },
];

function activate(context) {
  if (process.platform !== 'win32') {
    return;
  }
  context.subscriptions.push(
    vscode.commands.registerCommand('vscodeTabs.nextTab', () =>
      send('next', 'workbench.action.quickOpenPreviousRecentlyUsedEditorInGroup')),
    vscode.commands.registerCommand('vscodeTabs.previousTab', () =>
      send('previous', 'workbench.action.quickOpenLeastRecentlyUsedEditorInGroup')),
    vscode.window.onDidChangeActiveColorTheme(reportTheme),
    vscode.workspace.onDidChangeWorkspaceFolders(reportTheme),
    vscode.workspace.onDidChangeTextDocument(() => reportPrompt()),
    vscode.workspace.onDidSaveTextDocument(() => reportPrompt()),
    vscode.workspace.onDidCloseTextDocument(() => reportPrompt()),
    vscode.workspace.onDidChangeNotebookDocument(() => reportPrompt()),
    vscode.workspace.onDidSaveNotebookDocument(() => reportPrompt()),
    vscode.workspace.onDidCloseNotebookDocument(() => reportPrompt()),
    vscode.workspace.onDidChangeConfiguration((event) => {
      if (['workbench.colorTheme', 'workbench.preferredDarkColorTheme', 'workbench.preferredLightColorTheme',
        'workbench.preferredHighContrastColorTheme', 'workbench.preferredHighContrastLightColorTheme',
        'window.autoDetectColorScheme', 'window.autoDetectHighContrast',
        'workbench.colorCustomizations', 'workbench.hover.delay', 'workbench.modernUIFrostedGlass',
        'workbench.modernUIFrostedGlassOpacity', 'workbench.reduceTransparency', 'workbench.experimental.modernUI',
        'workbench.sizeCustomizations', 'window.density.layout', 'window.commandCenter', 'window.zoomLevel',
        'workbench.layoutControl.enabled', 'workbench.layoutControl.type']
        .some((section) => event.affectsConfiguration(section))) {
        reportTheme();
      }
      if (event.affectsConfiguration('window.dialogStyle') || event.affectsConfiguration('files.hotExit')) {
        reportPrompt();
      }
      if (event.affectsConfiguration('window.titleSeparator') && listener.socket && !listener.socket.connecting
        && !listener.socket.destroyed) {
        listener.socket.write(`${titleLine()}\n`);
      }
    }),
  );
  promptForSettings(context);
  listen();

  const configured = vscode.workspace.getConfiguration('vscodeTabs').get('executable');
  const executable = configured || path.join(context.extensionPath, 'bin', 'vscode-tabs.exe');
  if (!fs.existsSync(executable)) {
    return;
  }
  const helper = spawn(executable, [], { detached: true, stdio: 'ignore', windowsHide: true });
  helper.on('error', (error) => vscode.window.showWarningMessage(`Window Tabs could not start its helper: ${error.message}`));
  helper.unref();
}

const pipeName = () => `\\\\.\\pipe\\vscode-tabs-${os.userInfo().username}`;

const listener = { socket: undefined, timer: undefined, delay: 125, stopped: false, prompt: false };

function listen() {
  if (listener.stopped) {
    return;
  }
  const socket = net.connect(pipeName());
  const openedAt = Date.now();
  let buffer = '';
  listener.socket = socket;
  socket.setEncoding('utf8');
  socket.on('connect', () => {
    listener.prompt = willPrompt();
    socket.write(`listen\n${folderLine()}\n${titleLine()}\n${themeLine()}\nprompt ${listener.prompt ? 1 : 0}\n`);
  });
  socket.on('data', (chunk) => {
    buffer += chunk;
    let end;
    while ((end = buffer.indexOf('\n')) >= 0) {
      answer(socket, buffer.slice(0, end).trim());
      buffer = buffer.slice(end + 1);
    }
  });
  socket.on('error', () => {});
  socket.on('close', () => {
    if (listener.stopped) {
      return;
    }
    listener.delay = Date.now() - openedAt > 10000 ? 125 : Math.min(listener.delay * 2, 30000);
    listener.timer = setTimeout(listen, listener.delay);
  });
}

function answer(socket, line) {
  if (/^go \d+$/.test(line)) {
    vscode.commands.executeCommand('workbench.action.newWindow');
    return;
  }
  const any = /^new-window-any (\d+)$/.exec(line);
  const request = any ?? /^new-window (\d+) ?(.*)$/.exec(line);
  if (!request || (!any && !ownsWindow(request[2]))) {
    return;
  }
  socket.write(`claim ${request[1]}\n`);
}

function ownsWindow(folder) {
  if (!folder) {
    return vscode.window.state.focused;
  }
  const normalize = (value) => value.replace(/[\\/]+$/, '').toLowerCase();
  return [vscode.workspace.workspaceFolders?.[0]?.uri, vscode.workspace.workspaceFile]
    .filter((uri) => uri?.scheme === 'file')
    .some((uri) => normalize(uri.fsPath) === normalize(folder));
}

function reportTheme() {
  if (listener.socket && !listener.socket.connecting && !listener.socket.destroyed) {
    listener.socket.write(`${folderLine()}\n${themeLine()}\n`);
  }
  send('theme');
}

function reportPrompt() {
  const prompt = willPrompt();
  if (prompt === listener.prompt || !listener.socket || listener.socket.connecting || listener.socket.destroyed) {
    return;
  }
  listener.prompt = prompt;
  listener.socket.write(`prompt ${prompt ? 1 : 0}\n`);
}

function willPrompt() {
  const custom = vscode.workspace.getConfiguration('window').get('dialogStyle') === 'custom';
  const hotExitOff = vscode.workspace.getConfiguration('files').get('hotExit') === 'off';
  const dirty = vscode.workspace.textDocuments.some((document) => document.isDirty)
    || vscode.workspace.notebookDocuments.some((notebook) => notebook.isDirty);
  return custom && hotExitOff && dirty;
}

function titleLine() {
  const separator = vscode.workspace.getConfiguration('window').get('titleSeparator');
  return `title ${vscode.env.appName}\t${typeof separator === 'string' && separator ? separator : ' - '}`;
}

function folderLine() {
  const uri = vscode.workspace.workspaceFile ?? vscode.workspace.workspaceFolders?.[0]?.uri;
  return `folder ${uri?.scheme === 'file' ? uri.fsPath : ''}`;
}

const { Light, Dark, HighContrast, HighContrastLight } = vscode.ColorThemeKind;

const defaultColors = {
  'list.hoverBackground': { [Light]: '#f0f0f0', [Dark]: '#2a2d2e', [HighContrast]: '#ffffff1a', [HighContrastLight]: '#0f4a851a' },
  'list.inactiveSelectionBackground': { [Light]: '#e4e6f1', [Dark]: '#37373d', [HighContrastLight]: '#0f4a851a' },
  'icon.foreground': { [Light]: '#424242', [Dark]: '#c5c5c5', [HighContrast]: '#ffffff', [HighContrastLight]: '#292929' },
  'toolbar.hoverBackground': { [Light]: '#b8b8b850', [Dark]: '#5a5d5e50' },
  'titleBar.activeBackground': { [Light]: '#dddddd', [Dark]: '#3c3c3c', [HighContrast]: '#000000', [HighContrastLight]: '#ffffff' },
  'panelTitle.activeForeground': { [Light]: '#424242', [Dark]: '#e7e7e7', [HighContrast]: '#ffffff', [HighContrastLight]: '#292929' },
  focusBorder: { [Light]: '#0090f1', [Dark]: '#007fd4', [HighContrast]: '#f38518', [HighContrastLight]: '#006bbd' },
  'editorWidget.background': { [Light]: '#f3f3f3', [Dark]: '#252526', [HighContrast]: '#0c141f', [HighContrastLight]: '#ffffff' },
  foreground: { [Light]: '#616161', [Dark]: '#cccccc', [HighContrast]: '#ffffff', [HighContrastLight]: '#292929' },
  contrastBorder: { [HighContrast]: '#6fc3df', [HighContrastLight]: '#0f4a85' },
};

function themeLine() {
  const hover = vscode.workspace.getConfiguration('workbench').get('hover.delay');
  const fields = {
    delay: Number.isFinite(hover) ? Math.round(hover) : '',
    glass: glassOpacity(),
    glassAuto: vscode.workspace.getConfiguration('workbench').get('reduceTransparency') === 'auto' ? 1 : 0,
    gap: panelSpacing(),
    titleBar: vscode.workspace.getConfiguration('window').get('commandCenter') === true ? 35 : 30,
    ...themeChromeColors(),
  };
  return `theme ${Object.entries(fields).map(([key, value]) => `${key}=${value}`).join(' ')}`;
}

function panelSpacing() {
  const workbench = vscode.workspace.getConfiguration('workbench');
  if (workbench.get('experimental.modernUI') !== true
    || vscode.workspace.getConfiguration('window').get('density.layout') === 'compact') {
    return 0;
  }
  const spacing = workbench.get('sizeCustomizations')?.['panels.spacing'];
  return Number.isInteger(spacing) && spacing >= 0 && spacing <= 16 ? spacing : 4;
}

function glassOpacity() {
  const workbench = vscode.workspace.getConfiguration('workbench');
  const kind = vscode.window.activeColorTheme.kind;
  const enabled = workbench.get('experimental.modernUI') === true && workbench.get('modernUIFrostedGlass') === true
    && workbench.get('reduceTransparency') !== 'on' && workbench.get('reduceTransparency') !== true
    && kind !== HighContrast && kind !== HighContrastLight;
  const opacity = workbench.get('modernUIFrostedGlassOpacity');
  return enabled ? Math.min(100, Math.max(50, Number.isFinite(opacity) ? opacity : 80)) : 100;
}

function themeChromeColors() {
  try {
    const name = activeThemeName();
    const file = name && themeFile(name);
    if (!file) {
      return {};
    }
    const kind = vscode.window.activeColorTheme.kind;
    const colors = { ...themeColors(file), ...customColors(name) };
    const color = (...keys) => {
      for (const key of keys) {
        const value = typeof colors[key] === 'string' ? colors[key] : defaultColors[key]?.[kind];
        if (value) {
          return value;
        }
      }
      return '';
    };
    const highContrast = kind === HighContrast || kind === HighContrastLight;
    const widgetText = color('editorWidget.foreground', 'foreground');
    const widgetBorder = typeof colors['editorWidget.border'] === 'string'
      ? colors['editorWidget.border']
      : highContrast ? color('contrastBorder') : withAlpha(widgetText, 0.2);
    const panelText = color('panelTitle.activeForeground');
    const tabInactiveText = typeof colors['panelTitle.inactiveForeground'] === 'string'
      ? colors['panelTitle.inactiveForeground']
      : highContrast ? panelText : withAlpha(panelText, kind === Light ? 0.75 : 0.6);
    const shellBase = { [Light]: '#f3f3f3', [Dark]: '#252526', [HighContrast]: '#000000', [HighContrastLight]: '#ffffff' }[kind];
    return {
      bar: opaque(color('titleBar.activeBackground'), shellBase),
      tabActive: color('modernTab.activeBackground', 'list.inactiveSelectionBackground'),
      tabActiveBorder: highContrast ? color('contrastActiveBorder', 'focusBorder') : '',
      tabActiveText: color('modernTab.activeForeground', 'list.inactiveSelectionForeground', 'foreground'),
      tabInactiveText,
      tabHover: color('modernTab.hoverBackground', 'list.hoverBackground'),
      tabHoverText: color('modernTab.hoverForeground', 'list.hoverForeground', 'foreground'),
      icon: color('icon.foreground'),
      iconHover: color('toolbar.hoverBackground'),
      card: color('editorHoverWidget.background', 'editorWidget.background'),
      cardBorder: typeof colors['editorHoverWidget.border'] === 'string' ? colors['editorHoverWidget.border'] : widgetBorder,
      cardText: color('editorHoverWidget.foreground', 'editorWidget.foreground', 'foreground'),
    };
  } catch {
    return {};
  }
}

function opaque(color, base) {
  const channels = (value) => {
    let hex = value.replace('#', '');
    if (hex.length <= 4) {
      hex = [...hex].map((digit) => digit + digit).join('');
    }
    return /^[0-9a-f]{6}([0-9a-f]{2})?$/i.test(hex)
      ? [0, 2, 4, 6].map((at) => (at < hex.length ? parseInt(hex.slice(at, at + 2), 16) : 255))
      : undefined;
  };
  const top = channels(color);
  const under = channels(base);
  if (!top || !under) {
    return '';
  }
  const alpha = top[3] / 255;
  return `#${[0, 1, 2].map((i) => Math.round(under[i] + (top[i] - under[i]) * alpha).toString(16).padStart(2, '0')).join('')}`;
}

function withAlpha(color, alpha) {
  let hex = color.replace('#', '');
  if (hex.length <= 4) {
    hex = [...hex].map((digit) => digit + digit).join('');
  }
  if (!/^[0-9a-f]{6}([0-9a-f]{2})?$/i.test(hex)) {
    return '';
  }
  const own = hex.length === 8 ? parseInt(hex.slice(6), 16) / 255 : 1;
  return `#${hex.slice(0, 6)}${Math.round(own * alpha * 255).toString(16).padStart(2, '0')}`;
}

function activeThemeName() {
  const workbench = vscode.workspace.getConfiguration('workbench');
  const window = vscode.workspace.getConfiguration('window');
  const kind = vscode.window.activeColorTheme.kind;
  const highContrast = kind === vscode.ColorThemeKind.HighContrast || kind === vscode.ColorThemeKind.HighContrastLight;
  if ((highContrast && window.get('autoDetectHighContrast')) || window.get('autoDetectColorScheme')) {
    const preferred = {
      [vscode.ColorThemeKind.Light]: 'preferredLightColorTheme',
      [vscode.ColorThemeKind.Dark]: 'preferredDarkColorTheme',
      [vscode.ColorThemeKind.HighContrast]: 'preferredHighContrastColorTheme',
      [vscode.ColorThemeKind.HighContrastLight]: 'preferredHighContrastLightColorTheme',
    };
    return workbench.get(preferred[kind]);
  }
  return workbench.get('colorTheme');
}

function themeFile(name) {
  for (const extension of vscode.extensions.all) {
    for (const theme of extension.packageJSON?.contributes?.themes ?? []) {
      if ((theme.id ?? theme.label) === name && typeof theme.path === 'string') {
        return path.join(extension.extensionPath, theme.path);
      }
    }
  }
  return undefined;
}

function themeColors(file, depth = 0) {
  const theme = parseJsonc(fs.readFileSync(file, 'utf8'));
  const include = typeof theme.include === 'string' && theme.include.endsWith('.json') && depth < 8
    ? themeColors(path.join(path.dirname(file), theme.include), depth + 1)
    : {};
  return { ...include, ...(theme.colors ?? {}) };
}

function customColors(name) {
  const customizations = vscode.workspace.getConfiguration('workbench').get('colorCustomizations') ?? {};
  const unscoped = Object.fromEntries(Object.entries(customizations).filter(([key]) => !key.startsWith('[')));
  const scoped = Object.entries(customizations)
    .filter(([key, value]) => key.startsWith('[') && typeof value === 'object' && scopeMatches(key, name))
    .map(([, value]) => value);
  return Object.assign(unscoped, ...scoped);
}

function scopeMatches(key, name) {
  return [...key.matchAll(/\[([^\]]+)\]/g)].some(([, pattern]) => {
    const expression = pattern.replace(/[.+?^${}()|\\]/g, '\\$&').replace(/\*/g, '.*');
    return new RegExp(`^${expression}$`).test(name);
  });
}

function parseJsonc(text) {
  let json = '';
  for (let i = text.charCodeAt(0) === 0xfeff ? 1 : 0; i < text.length; i++) {
    const char = text[i];
    if (char === '"') {
      const start = i;
      for (i++; i < text.length && text[i] !== '"'; i++) {
        if (text[i] === '\\') {
          i++;
        }
      }
      json += text.slice(start, i + 1);
    } else if (char === '/' && text[i + 1] === '/') {
      while (i < text.length && text[i] !== '\n') {
        i++;
      }
      json += '\n';
    } else if (char === '/' && text[i + 1] === '*') {
      const end = text.indexOf('*/', i + 2);
      i = end < 0 ? text.length : end + 1;
    } else if (char === ',' && /^\s*[}\]]/.test(text.slice(i + 1, i + 200))) {
      continue;
    } else {
      json += char;
    }
  }
  return JSON.parse(json);
}

function send(command, fallback) {
  let connected = false;
  const socket = net.connect(pipeName());
  socket.on('connect', () => {
    connected = true;
  });
  socket.on('error', () => {
    if (!connected && fallback) {
      vscode.commands.executeCommand(fallback);
    }
  });
  socket.end(`${command}\n`);
}

async function promptForSettings(context) {
  if (context.globalState.get('settingsPromptDeclined')) {
    return;
  }
  const missing = requiredSettings.filter(
    (setting) => !setting.accepts(vscode.workspace.getConfiguration(setting.section).get(setting.name)),
  );
  if (missing.length === 0) {
    return;
  }
  const names = missing.map((setting) => `${setting.section}.${setting.name}`).join(', ');
  const choice = await vscode.window.showInformationMessage(
    `Window Tabs needs these settings changed: ${names}.`,
    'Apply',
    "Don't Ask Again",
  );
  if (choice === 'Apply') {
    for (const setting of missing) {
      const config = vscode.workspace.getConfiguration(setting.section);
      const value = setting.fix(config.inspect(setting.name)?.globalValue);
      await config.update(setting.name, value, vscode.ConfigurationTarget.Global);
    }
  } else if (choice === "Don't Ask Again") {
    await context.globalState.update('settingsPromptDeclined', true);
  }
}

function deactivate() {
  listener.stopped = true;
  clearTimeout(listener.timer);
  listener.socket?.destroy();
}

module.exports = { activate, deactivate };
