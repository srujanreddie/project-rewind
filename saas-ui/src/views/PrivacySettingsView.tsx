import { useState } from 'react'
import { FolderOpen, Globe, HardDrive, Plus, Shield, Trash2 } from 'lucide-react'
import { invokeRewind, type AppBridgeState } from '../bridge/rewindBridge'
import { AccentHeading, SectionEyebrow } from '../components/shell'

export interface PrivacySettingsViewProps {
  state: AppBridgeState
  onStateChanged: (next: AppBridgeState) => void
  onStatus: (msg: string) => void
}

function formatMb(bytes: number): string {
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}

export function PrivacySettingsView({
  state,
  onStateChanged,
  onStatus,
}: PrivacySettingsViewProps) {
  const [ruleType, setRuleType] = useState<'DOMAIN_REGEX' | 'APP_EXE' | 'WINDOW_TITLE_REGEX'>('DOMAIN_REGEX')
  const [pattern, setPattern] = useState('')

  const patchSettings = async (patch: Record<string, unknown>, label: string) => {
    const next = await invokeRewind<AppBridgeState>('updateSettings', patch)
    onStateChanged(next)
    onStatus(label)
  }

  const handleAddRule = async () => {
    if (!pattern.trim()) return
    try {
      const res = await invokeRewind<{ state: AppBridgeState }>('addPrivacyRule', {
        ruleType,
        pattern: pattern.trim(),
      })
      setPattern('')
      onStateChanged(res.state)
      onStatus('Privacy rule added and synced.')
    } catch (err) {
      onStatus(err instanceof Error ? err.message : 'Invalid privacy rule.')
    }
  }

  const handleDeleteRule = async (id: number) => {
    const next = await invokeRewind<AppBridgeState>('deletePrivacyRule', { id })
    onStateChanged(next)
    onStatus('Privacy rule removed.')
  }

  const handleCleanup = async () => {
    const res = await invokeRewind<{
      report: { expiredSnapshotsDeleted: number; capTrimmedSnapshotsDeleted: number }
      state: AppBridgeState
    }>('runStorageCleanup')
    onStateChanged(res.state)
    onStatus(
      `Cleanup complete: removed ${res.report.expiredSnapshotsDeleted} expired and ${res.report.capTrimmedSnapshotsDeleted} cap-trimmed snapshot(s).`,
    )
  }

  return (
    <section className="bg-obsidian-grid min-h-[calc(100vh-4rem)] py-10">
      <div className="mx-auto max-w-7xl space-y-8 px-5 lg:px-8">
        <div>
          <SectionEyebrow index="04" label="Controls & Privacy" surface="dark" />
          <AccentHeading
            as="h1"
            surface="dark"
            className="mt-2 text-2xl lg:text-3xl"
            segments={[
              { text: 'Privacy rules, ' },
              { text: 'storage & capture', accent: true },
              { text: ' settings' },
            ]}
          />
        </div>

        <div className="grid grid-cols-1 gap-6 lg:grid-cols-12">
          {/* Capture & Storage Settings */}
          <div className="space-y-5 rounded-xl border border-white/10 bg-[#121816] p-6 lg:col-span-5">
            <div className="flex items-center gap-2 border-b border-white/8 pb-3">
              <HardDrive className="h-4 w-4 text-[#00E5A0]" />
              <h2 className="text-sm font-semibold text-white">Capture & Retention</h2>
            </div>

            <div className="space-y-3 text-xs">
              <label className="flex items-center justify-between gap-3">
                <span className="text-white">Enable Auto-Save</span>
                <input
                  type="checkbox"
                  checked={state.settings.autoSaveEnabled}
                  onChange={(e) => void patchSettings({ autoSaveEnabled: e.target.checked }, 'Updated Auto-Save.')}
                  className="h-4 w-4 accent-[#00E5A0]"
                />
              </label>

              <label className="flex items-center justify-between gap-3">
                <span className="text-white">Start with Windows</span>
                <input
                  type="checkbox"
                  checked={state.settings.startWithWindows}
                  onChange={(e) => void patchSettings({ startWithWindows: e.target.checked }, 'Updated Windows Startup.')}
                  className="h-4 w-4 accent-[#00E5A0]"
                />
              </label>

              <label className="flex items-center justify-between gap-3">
                <span className="text-white">Minimize to Tray on Close</span>
                <input
                  type="checkbox"
                  checked={state.settings.minimizeToTrayOnClose}
                  onChange={(e) => void patchSettings({ minimizeToTrayOnClose: e.target.checked }, 'Updated tray behavior.')}
                  className="h-4 w-4 accent-[#00E5A0]"
                />
              </label>

              <label className="flex items-center justify-between gap-3">
                <span className="text-[#94A39E]">Auto-Save Interval</span>
                <select
                  value={state.settings.autoSaveIntervalSeconds}
                  onChange={(e) => void patchSettings({ autoSaveIntervalSeconds: Number(e.target.value) }, 'Updated interval.')}
                  className="rounded-lg border border-white/12 bg-[#0A0F0D] px-2.5 py-1.5 text-white"
                >
                  <option value={10}>Every 10s</option>
                  <option value={20}>Every 20s</option>
                  <option value={30}>Every 30s</option>
                  <option value={60}>Every 1m</option>
                  <option value={300}>Every 5m</option>
                </select>
              </label>

              <label className="flex items-center justify-between gap-3">
                <span className="text-[#94A39E]">Retention Window</span>
                <select
                  value={state.settings.retentionDays}
                  onChange={(e) => void patchSettings({ retentionDays: Number(e.target.value) }, 'Updated retention policy.')}
                  className="rounded-lg border border-white/12 bg-[#0A0F0D] px-2.5 py-1.5 text-white"
                >
                  <option value={7}>7 days</option>
                  <option value={14}>14 days</option>
                  <option value={30}>30 days</option>
                  <option value={90}>90 days</option>
                  <option value={0}>Unlimited</option>
                </select>
              </label>

              <div className="border-t border-white/8 pt-3">
                <div className="mb-1 flex justify-between text-[#94A39E]">
                  <span>Storage Cap: {state.settings.maxStorageCapMb} MB</span>
                  <span className="text-white">Used: {formatMb(state.dataDirectorySizeBytes)}</span>
                </div>
                <input
                  type="range"
                  min={500}
                  max={20480}
                  step={512}
                  value={Math.min(20480, state.settings.maxStorageCapMb)}
                  onChange={(e) => void patchSettings({ maxStorageCapMb: Number(e.target.value) }, 'Updated storage cap.')}
                  className="w-full accent-[#00E5A0]"
                />
              </div>

              <div className="flex flex-wrap gap-2 pt-2">
                <button
                  type="button"
                  onClick={handleCleanup}
                  className="inline-flex cursor-pointer items-center rounded-lg bg-[#00E5A0] px-3.5 py-2 text-xs font-semibold text-[#0A0F0D] hover:bg-[#00CC8E]"
                >
                  Run Cleanup Now
                </button>
                <button
                  type="button"
                  onClick={() => void invokeRewind('showBrowserExtensionSetup')}
                  className="inline-flex cursor-pointer items-center gap-1.5 rounded-lg border border-white/12 bg-[#0A0F0D] px-3 py-2 text-xs text-white hover:border-[#00E5A0]/50"
                >
                  <Globe className="h-3.5 w-3.5 text-[#00E5A0]" />
                  <span>Extension ({state.connectedBrowsers.length})</span>
                </button>
                <button
                  type="button"
                  onClick={() => void invokeRewind('openDataFolder')}
                  className="inline-flex cursor-pointer items-center gap-1.5 rounded-lg border border-white/12 bg-[#0A0F0D] px-3 py-2 text-xs text-white hover:border-[#00E5A0]/50"
                >
                  <FolderOpen className="h-3.5 w-3.5 text-[#00E5A0]" />
                  <span>Data Folder</span>
                </button>
              </div>
            </div>
          </div>

          {/* Privacy Rules Table */}
          <div className="rounded-xl border border-white/10 bg-[#121816] p-6 lg:col-span-7">
            <div className="mb-4 flex items-center gap-2 border-b border-white/8 pb-3">
              <Shield className="h-4 w-4 text-[#00E5A0]" />
              <h2 className="text-sm font-semibold text-white">Privacy Blocklist & Clipboard Shield</h2>
            </div>

            <div className="mb-4 flex flex-wrap gap-2">
              <select
                value={ruleType}
                onChange={(e) => setRuleType(e.target.value as 'DOMAIN_REGEX' | 'APP_EXE' | 'WINDOW_TITLE_REGEX')}
                className="h-9 rounded-lg border border-white/12 bg-[#0A0F0D] px-3 text-xs text-white"
              >
                <option value="DOMAIN_REGEX">DOMAIN_REGEX</option>
                <option value="APP_EXE">APP_EXE</option>
                <option value="WINDOW_TITLE_REGEX">WINDOW_TITLE_REGEX</option>
              </select>

              <input
                type="text"
                value={pattern}
                onChange={(e) => setPattern(e.target.value)}
                onKeyDown={(e) => e.key === 'Enter' && void handleAddRule()}
                placeholder="e.g. (^|\.)mybank\.com$ or KeePass.exe"
                className="h-9 min-w-[200px] flex-1 rounded-lg border border-white/12 bg-[#0A0F0D] px-3 text-xs text-white placeholder:text-[#94A39E]/60"
              />

              <button
                type="button"
                onClick={handleAddRule}
                className="inline-flex h-9 cursor-pointer items-center gap-1.5 rounded-lg bg-[#00E5A0] px-3.5 text-xs font-semibold text-[#0A0F0D] hover:bg-[#00CC8E]"
              >
                <Plus className="h-3.5 w-3.5" />
                <span>Add Rule</span>
              </button>
            </div>

            <ul className="max-h-80 space-y-2 overflow-y-auto pr-1">
              {state.privacyRules.map((rule) => (
                <li
                  key={rule.id}
                  className="flex items-center justify-between gap-3 rounded-lg border border-white/8 bg-[#0A0F0D] px-3.5 py-2.5 text-xs"
                >
                  <div className="min-w-0 flex-1">
                    <span className="mr-2 rounded border border-[#00E5A0]/30 bg-[#00E5A0]/10 px-1.5 py-0.5 text-[10px] font-semibold text-[#00E5A0]">
                      {rule.ruleType}
                    </span>
                    <span className="font-mono text-white">{rule.pattern}</span>
                  </div>
                  <button
                    type="button"
                    onClick={() => void handleDeleteRule(rule.id)}
                    aria-label="Delete rule"
                    className="cursor-pointer text-[#94A39E] hover:text-red-400"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </li>
              ))}
            </ul>
          </div>
        </div>
      </div>
    </section>
  )
}
