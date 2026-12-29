const { execFileSync } = require('node:child_process')
const { mkdirSync } = require('node:fs')
const { join } = require('node:path')

if (process.platform === 'win32') {
  const root = join(__dirname, '..')
  const output = join(root, 'out')
  const framework = join(process.env.SystemRoot, 'Microsoft.NET', 'Framework64', 'v4.0.30319')
  const metadata = join(process.env.SystemRoot, 'System32', 'WinMetadata')
  mkdirSync(output, { recursive: true })
  execFileSync(
    join(framework, 'csc.exe'),
    [
      '/nologo',
      '/target:exe',
      '/optimize+',
      '/reference:System.Drawing.dll',
      '/reference:' + join(framework, 'System.Runtime.dll'),
      '/reference:' + join(framework, 'System.Runtime.WindowsRuntime.dll'),
      ...['Foundation', 'Globalization', 'Graphics', 'Media', 'Security', 'Storage'].map(
        (name) => '/reference:' + join(metadata, `Windows.${name}.winmd`)
      ),
      '/out:' + join(output, 'tft-ready-check.exe'),
      join(__dirname, 'TftReadyCheck.cs'),
      join(__dirname, 'TftAcceptText.cs'),
      join(__dirname, 'TftWindowCapture.cs')
    ],
    { stdio: 'inherit' }
  )
}
