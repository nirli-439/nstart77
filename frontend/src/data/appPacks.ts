// Curated one-click app install packs.
// Every `wingetId` below was verified with `winget show --id <id> --exact` and every
// `chocoId` against the Chocolatey community feed (2026-12-04). Installs go through
// winget first and fall back to Chocolatey when winget is missing or fails.

export interface AppPackApp {
  /** Stable key used for selection/progress state */
  key: string;
  name: string;
  description: string;
  wingetId?: string;
  chocoId?: string;
  /** Official download page, offered as an alternative to the package managers */
  homepage?: string;
  recommended?: boolean;
  /** Unchecked by default (heavy or niche installs) */
  optional?: boolean;
}

export interface AppPack {
  id: string;
  name: string;
  description: string;
  icon: string;
  color: string;
  apps: AppPackApp[];
}

export const APP_PACKS: AppPack[] = [
  {
    id: 'essentials',
    name: 'Essentials',
    description: 'The first things to install on a fresh Windows PC',
    icon: 'sparkles',
    color: '#F59E0B',
    apps: [
      { key: 'chrome', name: 'Google Chrome', description: 'Web browser', wingetId: 'Google.Chrome', chocoId: 'googlechrome' },
      { key: 'firefox', name: 'Mozilla Firefox', description: 'Privacy-focused web browser', wingetId: 'Mozilla.Firefox', chocoId: 'firefox', optional: true },
      { key: 'brave', name: 'Brave', description: 'Chromium browser with built-in ad blocking', wingetId: 'Brave.Brave', chocoId: 'brave', optional: true },
      { key: 'mister-dm', name: 'Mister Download Manager', description: 'Fast, modern download manager by Ahmed Nefzaoui', wingetId: 'AhmedNefzaoui.MisterDownloadManager', homepage: 'https://misterdownloadmanager.com/', recommended: true },
      { key: '7zip', name: '7-Zip', description: 'Archive manager (zip, 7z, rar...)', wingetId: '7zip.7zip', chocoId: '7zip' },
      { key: 'vlc', name: 'VLC Media Player', description: 'Plays every video & audio format', wingetId: 'VideoLAN.VLC', chocoId: 'vlc' },
      { key: 'powertoys', name: 'Microsoft PowerToys', description: 'Windows power-user utilities', wingetId: 'Microsoft.PowerToys', chocoId: 'powertoys' },
      { key: 'everything', name: 'Everything', description: 'Instant file name search', wingetId: 'voidtools.Everything', chocoId: 'everything' },
      { key: 'sharex', name: 'ShareX', description: 'Screenshots, screen recording & sharing', wingetId: 'ShareX.ShareX', chocoId: 'sharex' },
      { key: 'notepadpp', name: 'Notepad++', description: 'Fast text & code editor', wingetId: 'Notepad++.Notepad++', chocoId: 'notepadplusplus' },
    ],
  },
  {
    id: 'developer',
    name: 'Developer',
    description: 'Git, editors, runtimes and containers',
    icon: 'code',
    color: '#3B82F6',
    apps: [
      { key: 'git', name: 'Git', description: 'Distributed version control', wingetId: 'Git.Git', chocoId: 'git' },
      { key: 'vscode', name: 'Visual Studio Code', description: 'Code editor', wingetId: 'Microsoft.VisualStudioCode', chocoId: 'vscode' },
      { key: 'wt', name: 'Windows Terminal', description: 'Modern tabbed terminal', wingetId: 'Microsoft.WindowsTerminal', chocoId: 'microsoft-windows-terminal' },
      { key: 'pwsh', name: 'PowerShell 7', description: 'Cross-platform PowerShell', wingetId: 'Microsoft.PowerShell', chocoId: 'powershell-core' },
      { key: 'node-lts', name: 'Node.js LTS', description: 'JavaScript runtime (LTS)', wingetId: 'OpenJS.NodeJS.LTS', chocoId: 'nodejs-lts' },
      { key: 'python', name: 'Python 3.13', description: 'Python interpreter', wingetId: 'Python.Python.3.13', chocoId: 'python' },
      { key: 'gh', name: 'GitHub CLI', description: 'GitHub from the command line', wingetId: 'GitHub.cli', chocoId: 'gh' },
      { key: 'gh-desktop', name: 'GitHub Desktop', description: 'Git GUI client', wingetId: 'GitHub.GitHubDesktop', chocoId: 'github-desktop', optional: true },
      { key: 'docker', name: 'Docker Desktop', description: 'Containers (requires WSL2, large download)', wingetId: 'Docker.DockerDesktop', chocoId: 'docker-desktop', optional: true },
      { key: 'dotnet8', name: '.NET 8 SDK', description: 'Build .NET apps', wingetId: 'Microsoft.DotNet.SDK.8', optional: true },
      { key: 'postman', name: 'Postman', description: 'API client', wingetId: 'Postman.Postman', chocoId: 'postman', optional: true },
    ],
  },
  {
    id: 'ai',
    name: 'AI Tools',
    description: 'Desktop AI assistants, AI editors and local LLM runners',
    icon: 'brain',
    color: '#A855F7',
    apps: [
      { key: 'chatgpt', name: 'ChatGPT', description: 'OpenAI ChatGPT desktop app', wingetId: 'OpenAI.ChatGPT', chocoId: 'chatgpt' },
      { key: 'claude', name: 'Claude', description: 'Anthropic Claude desktop app', wingetId: 'Anthropic.Claude', chocoId: 'claude' },
      { key: 'cursor', name: 'Cursor', description: 'AI-first code editor', wingetId: 'Anysphere.Cursor', chocoId: 'cursoride' },
      { key: 'ollama', name: 'Ollama', description: 'Run open LLMs locally', wingetId: 'Ollama.Ollama', chocoId: 'ollama' },
      { key: 'lmstudio', name: 'LM Studio', description: 'Discover & run local LLMs with a GUI', wingetId: 'ElementLabs.LMStudio', chocoId: 'lmstudio' },
      { key: 'jan', name: 'Jan', description: 'Offline ChatGPT alternative', wingetId: 'Jan.Jan', optional: true },
    ],
  },
  {
    id: 'productivity',
    name: 'Productivity',
    description: 'Notes, tasks and team communication',
    icon: 'check-square',
    color: '#10B981',
    apps: [
      { key: 'notion', name: 'Notion', description: 'Docs, wikis & projects', wingetId: 'Notion.Notion', chocoId: 'notion' },
      { key: 'obsidian', name: 'Obsidian', description: 'Markdown knowledge base', wingetId: 'Obsidian.Obsidian', chocoId: 'obsidian' },
      { key: 'ticktick', name: 'TickTick', description: 'To-do list & habit tracker', wingetId: 'Appest.TickTick' },
      { key: 'todoist', name: 'Todoist', description: 'Task manager', wingetId: 'Doist.Todoist', chocoId: 'todoist', optional: true },
      { key: 'logseq', name: 'Logseq', description: 'Outliner & journal', wingetId: 'Logseq.Logseq', chocoId: 'logseq', optional: true },
      { key: 'slack', name: 'Slack', description: 'Team chat', wingetId: 'SlackTechnologies.Slack', chocoId: 'slack' },
      { key: 'zoom', name: 'Zoom Workplace', description: 'Video meetings', wingetId: 'Zoom.Zoom', chocoId: 'zoom', optional: true },
      { key: 'thunderbird', name: 'Thunderbird', description: 'Email client', wingetId: 'Mozilla.Thunderbird', chocoId: 'thunderbird', optional: true },
    ],
  },
  {
    id: 'media',
    name: 'Media & Creative',
    description: 'Music, recording, editing and image tools',
    icon: 'film',
    color: '#EC4899',
    apps: [
      { key: 'spotify', name: 'Spotify', description: 'Music streaming', wingetId: 'Spotify.Spotify', chocoId: 'spotify' },
      { key: 'obs', name: 'OBS Studio', description: 'Screen recording & streaming', wingetId: 'OBSProject.OBSStudio', chocoId: 'obs-studio' },
      { key: 'handbrake', name: 'HandBrake', description: 'Video transcoder', wingetId: 'HandBrake.HandBrake', chocoId: 'handbrake' },
      { key: 'audacity', name: 'Audacity', description: 'Audio editor', wingetId: 'Audacity.Audacity', chocoId: 'audacity' },
      { key: 'gimp', name: 'GIMP', description: 'Image editor', wingetId: 'GIMP.GIMP.3', chocoId: 'gimp' },
      { key: 'imageglass', name: 'ImageGlass', description: 'Lightweight image viewer', wingetId: 'DuongDieuPhap.ImageGlass' },
      { key: 'krita', name: 'Krita', description: 'Digital painting', wingetId: 'KDE.Krita', chocoId: 'krita', optional: true },
      { key: 'inkscape', name: 'Inkscape', description: 'Vector graphics editor', wingetId: 'Inkscape.Inkscape', chocoId: 'inkscape', optional: true },
      { key: 'ffmpeg', name: 'FFmpeg', description: 'Media converter CLI', wingetId: 'Gyan.FFmpeg', chocoId: 'ffmpeg', optional: true },
      { key: 'discord', name: 'Discord', description: 'Voice & chat', wingetId: 'Discord.Discord', chocoId: 'discord', optional: true },
    ],
  },
  {
    id: 'security',
    name: 'Security & Privacy',
    description: 'Password managers, encryption, VPN and malware scanning',
    icon: 'shield',
    color: '#EF4444',
    apps: [
      { key: 'bitwarden', name: 'Bitwarden', description: 'Open-source password manager', wingetId: 'Bitwarden.Bitwarden', chocoId: 'bitwarden' },
      { key: 'bitwarden-cli', name: 'Bitwarden CLI', description: 'Bitwarden vault from the terminal (bw)', wingetId: 'Bitwarden.CLI', chocoId: 'bitwarden-cli' },
      { key: 'keepassxc', name: 'KeePassXC', description: 'Offline password manager', wingetId: 'KeePassXCTeam.KeePassXC', chocoId: 'keepassxc' },
      { key: 'protonvpn', name: 'Proton VPN', description: 'Free, no-logs VPN', wingetId: 'Proton.ProtonVPN', chocoId: 'protonvpn', optional: true },
      { key: 'protonpass', name: 'Proton Pass', description: 'End-to-end encrypted password manager', wingetId: 'Proton.ProtonPass', optional: true },
      { key: 'cryptomator', name: 'Cryptomator', description: 'Encrypt your cloud files', wingetId: 'Cryptomator.Cryptomator', optional: true },
      { key: 'malwarebytes', name: 'Malwarebytes', description: 'Malware scanner', wingetId: 'Malwarebytes.Malwarebytes', chocoId: 'malwarebytes', optional: true },
    ],
  },
];

export function appInstalledKeys(app: AppPackApp): string[] {
  const keys: string[] = [];
  if (app.wingetId) keys.push(`winget:${app.wingetId}`.toLowerCase());
  if (app.chocoId) keys.push(`choco:${app.chocoId}`.toLowerCase());
  return keys;
}

export function installCommandFor(app: AppPackApp): string {
  if (app.wingetId) return `winget install --id ${app.wingetId} --exact --accept-package-agreements --accept-source-agreements`;
  if (app.chocoId) return `choco install ${app.chocoId} -y`;
  return '';
}
