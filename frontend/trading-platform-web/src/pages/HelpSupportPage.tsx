import React, { useState } from 'react';
import { Link } from 'react-router-dom';
import { 
  HelpCircle, 
  ExternalLink, 
  Copy, 
  Check, 
  ShieldCheck, 
  Layers, 
  Key, 
  Server, 
  Clock, 
  AlertTriangle, 
  Cpu, 
  Terminal,
  Zap,
  ArrowRight,
  Sparkles,
  PlayCircle
} from 'lucide-react';

export const HelpSupportPage: React.FC = () => {
  const [activeTab, setActiveTab] = useState<'upstox' | 'zerodha' | 'mock' | 'ai' | 'telegram' | 'docker' | 'safety'>('ai');
  const [copiedText, setCopiedText] = useState<string | null>(null);

  const redirectUrl = `${window.location.origin}/brokers/callback`;

  const copyToClipboard = (text: string, label: string) => {
    navigator.clipboard.writeText(text);
    setCopiedText(label);
    setTimeout(() => setCopiedText(null), 2500);
  };

  return (
    <div className="space-y-6 max-w-5xl mx-auto">
      {/* Page Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
        <div>
          <div className="flex items-center gap-2">
            <span className="p-1.5 rounded-lg bg-sky-500/10 text-sky-400 border border-sky-500/30">
              <HelpCircle size={20} />
            </span>
            <h1 className="text-2xl sm:text-3xl font-extrabold text-white tracking-tight">
              Help &amp; Broker Setup Guide
            </h1>
          </div>
          <p className="text-xs sm:text-sm text-slate-400 mt-1">
            Complete step-by-step instructions, direct links, and copyable URLs to configure your trading brokers.
          </p>
        </div>

        <Link
          to="/brokers"
          className="inline-flex items-center gap-1.5 px-4 py-2 bg-gradient-to-r from-sky-500 to-indigo-600 hover:from-sky-400 hover:to-indigo-500 text-white rounded-lg text-xs font-semibold shadow-md shadow-sky-500/20 transition self-start sm:self-auto"
        >
          <Layers size={14} />
          Go to Brokers Page
          <ArrowRight size={14} />
        </Link>
      </div>

      {/* Tabs */}
      <div className="flex flex-wrap gap-2 border-b border-slate-800 pb-3">
        {[
          { id: 'ai', label: '1. Strategies & OI Guide', icon: Sparkles },
          { id: 'telegram', label: '2. Telegram & Alerts', icon: Zap },
          { id: 'zerodha', label: '3. Zerodha Kite Connect', icon: Key },
          { id: 'upstox', label: '4. Upstox API Guide', icon: Layers },
          { id: 'mock', label: '5. Paper Simulator', icon: Cpu },
          { id: 'safety', label: '6. Safety & 60s Gate', icon: ShieldCheck },
          { id: 'docker', label: '7. Server & Database', icon: Server },
        ].map((tab) => {
          const Icon = tab.icon;
          const isActive = activeTab === tab.id;
          return (
            <button
              key={tab.id}
              onClick={() => setActiveTab(tab.id as any)}
              className={`flex items-center gap-2 px-3.5 py-2 rounded-lg text-xs font-semibold transition ${
                isActive
                  ? 'bg-sky-500 text-white shadow-md shadow-sky-500/20'
                  : 'bg-slate-900 text-slate-400 hover:text-white hover:bg-slate-800 border border-slate-800'
              }`}
            >
              <Icon size={14} />
              {tab.label}
            </button>
          );
        })}
      </div>

      {/* TAB 0: AI CO-PILOT & TRIALS */}
      {activeTab === 'ai' && (
        <div className="space-y-6">
          <div className="p-4 rounded-xl bg-slate-900 border border-slate-800">
            <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
              <div>
                <h2 className="text-base font-bold text-white flex items-center gap-2">
                  AI Market Expert Co-Pilot &amp; Mock Trials
                  <span className="px-2 py-0.5 rounded text-[10px] font-bold bg-amber-500/20 text-amber-300 border border-amber-500/30">
                    Live Engine
                  </span>
                </h2>
                <p className="text-xs text-slate-400 mt-0.5">
                  Autonomous algorithmic equity analyst powered by configurable AI and quantitative models.
                </p>
              </div>

              <Link
                to="/ai-advisor"
                className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-gradient-to-r from-amber-500 to-indigo-600 hover:from-amber-400 hover:to-indigo-500 text-white rounded-lg text-xs font-semibold shadow-md shadow-amber-500/20 transition self-start sm:self-auto"
              >
                <Sparkles size={14} />
                Open AI Co-Pilot
                <ArrowRight size={14} />
              </Link>
            </div>
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            {/* Card 1: 21-EMA Pullback */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2.5">
              <div className="flex items-center gap-2 text-amber-400 text-xs font-bold uppercase tracking-wider">
                <Zap size={16} />
                1. 21-EMA Pullback (Two-Stage)
              </div>
              <p className="text-xs text-slate-300 leading-relaxed">
                Finds liquid F&amp;O stocks up <strong>1.0%–2.5%</strong> in an uptrend (<code>9-EMA &gt; 21-EMA</code> &amp; 15m uptrend):
              </p>
              <ul className="list-disc list-inside text-xs text-slate-300 space-y-1">
                <li><strong>Stage A — READY AT 21-EMA:</strong> Watch-only notice when price dips to the 21-EMA. <em>No order is placed yet.</em></li>
                <li><strong>Stage B — BOUNCE TRIGGERED:</strong> Sends a 60s order request only after a green 5m candle bounces above 21-EMA with volume.</li>
              </ul>
            </div>

            {/* Card 2: 5m ORB Breakout */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2.5">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <PlayCircle size={16} />
                2. 5m ORB Breakout (09:15–09:20 IST)
              </div>
              <p className="text-xs text-slate-300 leading-relaxed">
                Marks the first 5-minute High/Low (<code>09:15–09:20 IST</code>) and triggers when a liquid F&amp;O stock breaks above that High with RSI &amp; volume confirmation.
              </p>
              <div className="p-2.5 rounded-lg bg-slate-950 border border-slate-800 text-[11px] text-slate-400">
                Built-in guards skip spikes already &gt;1.0% above OR High and block trades running into a Call OI wall.
              </div>
            </div>

            {/* Card 3: Reading Call OI Change & Put OI Change */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2.5">
              <div className="flex items-center gap-2 text-emerald-400 text-xs font-bold uppercase tracking-wider">
                <Sparkles size={16} />
                3. How to Read Call &amp; Put OI Change
              </div>
              <p className="text-xs text-slate-300 leading-relaxed">
                Every suggestion shows live NSE Option Chain smart-money flow:
              </p>
              <ul className="list-disc list-inside text-xs text-slate-300 space-y-1">
                <li><strong>Call OI Chg Negative (e.g. -2.16L) + Put OI Chg Positive (+2.45L):</strong> Strongest Bullish signal (Call sellers exiting + Put writers building support).</li>
                <li><strong>Put OI Chg &gt; Call OI Chg:</strong> Bullish support building.</li>
                <li><strong>Wall: ₹1,500:</strong> Heavy Call OI overhead — good place to book profit.</li>
              </ul>
            </div>

            {/* Card 4: Auto-Select Best (Option vs Stock) */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2.5">
              <div className="flex items-center gap-2 text-purple-400 text-xs font-bold uppercase tracking-wider">
                <Cpu size={16} />
                4. Option vs Stock (Auto-Select Best)
              </div>
              <p className="text-xs text-slate-300 leading-relaxed">
                Under <strong>Risk &amp; Strategy &rarr; Intraday Instrument Mode</strong>, choose <em>Auto-Select Best</em>, <em>Equity Only</em>, or <em>Options Only</em>. The engine picks <strong>only one</strong> per symbol (never both):
              </p>
              <ul className="list-disc list-inside text-xs text-slate-300 space-y-1">
                <li><strong>[OPTION]:</strong> Picked when Option OI/spread is liquid, IV &le; 40%, Bullish OI, and 1 lot fits your budget.</li>
                <li><strong>[EQUITY]:</strong> Picked when Option spreads are wide, IV is high, or 1 lot exceeds your max order value.</li>
              </ul>
            </div>

            {/* Card 5: Tabs Overview */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2.5 md:col-span-2">
              <div className="flex items-center gap-2 text-indigo-400 text-xs font-bold uppercase tracking-wider">
                <Layers size={16} />
                5. AI Co-Pilot Tabs at a Glance
              </div>
              <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-4 gap-3 text-xs text-slate-300">
                <div className="p-3 rounded-lg bg-slate-950 border border-slate-800">
                  <strong className="text-emerald-300 block mb-1">Broker Portfolio</strong>
                  Shows your existing Zerodha holdings, P&amp;L, and Hold/Book/Exit verdicts.
                </div>
                <div className="p-3 rounded-lg bg-slate-950 border border-slate-800">
                  <strong className="text-sky-300 block mb-1">Special Monitor</strong>
                  Live price, EMA &amp; RSI tracking for your custom priority watchlist.
                </div>
                <div className="p-3 rounded-lg bg-slate-950 border border-slate-800">
                  <strong className="text-amber-300 block mb-1">AI Multi-Model</strong>
                  Fresh F&amp;O <code>STRONG BUY</code> &amp; <code>BUY THE DIP</code> ideas (excludes existing holdings).
                </div>
                <div className="p-3 rounded-lg bg-slate-950 border border-slate-800">
                  <strong className="text-purple-300 block mb-1">SEBI Whale Deals</strong>
                  NSE Bulk &amp; Block institutional deals to spot smart-money accumulation.
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB: TELEGRAM & ALERTS */}
      {activeTab === 'telegram' && (
        <div className="space-y-6">
          <div className="p-4 rounded-xl bg-slate-900 border border-slate-800 flex flex-col sm:flex-row sm:items-center justify-between gap-3">
            <div>
              <h2 className="text-base font-bold text-white flex items-center gap-2">
                Telegram Bot Push Alerts (@Strikesutra_bot)
                <span className="px-2 py-0.5 rounded text-[10px] font-bold bg-sky-500/20 text-sky-300 border border-sky-500/30">
                  Mobile + Windows + macOS
                </span>
              </h2>
              <p className="text-xs text-slate-400 mt-0.5">
                Get instant alerts even when your browser tab is closed or in the background.
              </p>
            </div>
            <Link
              to="/settings"
              className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-sky-600 hover:bg-sky-500 text-white rounded-lg text-xs font-semibold transition self-start sm:self-auto"
            >
              Open Risk &amp; Strategy
              <ArrowRight size={14} />
            </Link>
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2.5">
              <div className="text-sky-400 text-xs font-bold uppercase tracking-wider">Step 1: Link Your Personal Telegram</div>
              <ol className="list-decimal list-inside text-xs text-slate-300 space-y-1.5">
                <li>Go to <strong>Risk &amp; Strategy</strong> &rarr; scroll to <strong>Telegram Bot Push Alerts</strong>.</li>
                <li>Click <strong>Connect My Telegram</strong> — it opens <code>@Strikesutra_bot</code>.</li>
                <li>Tap <strong>Start</strong> in Telegram once. Your login is now linked!</li>
              </ol>
            </div>

            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2.5">
              <div className="text-emerald-400 text-xs font-bold uppercase tracking-wider">Step 2: Private DM vs. Signal Group</div>
              <ul className="list-disc list-inside text-xs text-slate-300 space-y-1.5">
                <li><strong>Your Private DM:</strong> 60s trade approvals with 1-tap <strong>❌ REJECT ORDER NOW</strong>, order fills, Zerodha 06:00 IST re-auth reminders, and 15:35 IST EOD P&amp;L.</li>
                <li><strong>Signal Group:</strong> Market-wide stock ideas &amp; NIFTY regime only (never shows your personal funds or orders).</li>
              </ul>
            </div>

            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2.5 md:col-span-2">
              <div className="text-amber-400 text-xs font-bold uppercase tracking-wider">Bot Commands (Tap <code>/</code> in Telegram — No Need to Memorize)</div>
              <div className="grid grid-cols-1 sm:grid-cols-4 gap-3 text-xs">
                <div className="p-3 rounded-lg bg-slate-950 border border-slate-800">
                  <code className="text-sky-300 font-bold">/status</code>
                  <p className="text-slate-400 mt-1">Your active brokers, funds, NIFTY regime &amp; open positions.</p>
                </div>
                <div className="p-3 rounded-lg bg-slate-950 border border-slate-800">
                  <code className="text-sky-300 font-bold">/pnl</code>
                  <p className="text-slate-400 mt-1">Today&apos;s realized &amp; unrealized P&amp;L across all your brokers.</p>
                </div>
                <div className="p-3 rounded-lg bg-slate-950 border border-slate-800">
                  <code className="text-rose-400 font-bold">/killswitch</code>
                  <p className="text-slate-400 mt-1">Emergency halt all automated trading on your accounts.</p>
                </div>
                <div className="p-3 rounded-lg bg-slate-950 border border-slate-800">
                  <code className="text-sky-300 font-bold">/help</code>
                  <p className="text-slate-400 mt-1">Lists all available commands inside Telegram.</p>
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB 1: UPSTOX */}
      {activeTab === 'upstox' && (
        <div className="space-y-6">
          <div className="p-4 rounded-xl bg-slate-900 border border-slate-800">
            <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
              <div>
                <h2 className="text-base font-bold text-white flex items-center gap-2">
                  Upstox Developer Integration Guide
                  <span className="px-2 py-0.5 rounded text-[10px] font-bold bg-purple-500/20 text-purple-300 border border-purple-500/30">
                    REST API v2
                  </span>
                </h2>
                <p className="text-xs text-slate-400 mt-0.5">
                  Connect your Upstox trading account with automated order routing and portfolio synchronization.
                </p>
              </div>

              <a
                href="https://developer.upstox.com"
                target="_blank"
                rel="noreferrer"
                className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-slate-800 hover:bg-slate-700 text-sky-400 rounded-lg text-xs font-semibold border border-slate-700 transition shrink-0"
              >
                Upstox Developer Portal
                <ExternalLink size={13} />
              </a>
            </div>
          </div>

          {/* Step-by-Step Cards */}
          <div className="grid grid-cols-1 gap-4">
            {/* Step 1 */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">1</span>
                Login to Upstox Developer Portal
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                Go to <a href="https://developer.upstox.com" target="_blank" rel="noreferrer" className="text-sky-400 underline font-semibold">developer.upstox.com</a> and sign in using your Upstox mobile number, 6-digit PIN, and OTP.
              </p>
            </div>

            {/* Step 2 */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">2</span>
                Create a New API Application
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                In your developer dashboard, click on <strong>"My Apps"</strong> &rarr; <strong>"New App"</strong>. Enter an app title such as <code className="text-sky-300 bg-slate-950 px-1 py-0.5 rounded">Algo Trading Platform</code>.
              </p>
            </div>

            {/* Step 3 - Redirect URL */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-sky-500/30 space-y-3">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">3</span>
                Crucial Step: Configure the Redirect URL
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                Under the <strong>"Redirect URL"</strong> field in your Upstox app settings, enter this exact callback URL:
              </p>
              <div className="ml-7 flex items-center gap-2 p-2.5 rounded-lg bg-slate-950 border border-slate-800">
                <code className="text-xs font-mono text-emerald-400 flex-1 truncate">{redirectUrl}</code>
                <button
                  onClick={() => copyToClipboard(redirectUrl, 'redirect')}
                  className="flex items-center gap-1 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 text-xs font-semibold transition"
                >
                  {copiedText === 'redirect' ? <Check size={13} className="text-emerald-400" /> : <Copy size={13} />}
                  {copiedText === 'redirect' ? 'Copied' : 'Copy URL'}
                </button>
              </div>
              <p className="text-[11px] text-slate-400 pl-7">
                ⚠️ If the redirect URL does not match exactly, Upstox will reject the OAuth login callback.
              </p>
            </div>

            {/* Step 4 */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">4</span>
                Copy API Key and API Secret
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                Once created, click on your app in the Upstox portal to reveal:
              </p>
              <ul className="list-disc list-inside text-xs text-slate-300 space-y-1 pl-9">
                <li><strong>API Key</strong> (e.g. <code className="text-sky-300 bg-slate-950 px-1 rounded">2501xxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx</code>)</li>
                <li><strong>API Secret</strong> (a secret string generated for your app)</li>
              </ul>
            </div>

            {/* Step 5 */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">5</span>
                Connect &amp; Authenticate in this Platform
              </div>
              <ol className="list-decimal list-inside text-xs text-slate-300 space-y-1 pl-9">
                <li>Open <Link to="/brokers" className="text-sky-400 underline font-semibold">Brokers &amp; Accounts</Link> in the navigation.</li>
                <li>Click <strong>"Connect New Broker"</strong> and pick <strong>Upstox</strong>.</li>
                <li>Paste your API Key and API Secret, choose Paper or Live mode, and click <strong>"Connect Broker"</strong>.</li>
                <li>On the newly created Upstox card, click the green <strong>"Log In / Authorize"</strong> button.</li>
                <li>Approve permissions in the Upstox OAuth window. You will be redirected back with a green <strong>"Active &amp; Authenticated"</strong> badge!</li>
              </ol>
            </div>
          </div>
        </div>
      )}

      {/* TAB 2: ZERODHA */}
      {activeTab === 'zerodha' && (
        <div className="space-y-6">
          <div className="p-4 rounded-xl bg-slate-900 border border-slate-800">
            <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
              <div>
                <h2 className="text-base font-bold text-white flex items-center gap-2">
                  Zerodha Kite Connect Setup Guide
                  <span className="px-2 py-0.5 rounded text-[10px] font-bold bg-amber-500/20 text-amber-300 border border-amber-500/30">
                    Kite Connect 3.0
                  </span>
                </h2>
                <p className="text-xs text-slate-400 mt-0.5">
                  Connect your Zerodha account using the official Kite Connect developer API.
                </p>
              </div>

              <a
                href="https://developers.kite.trade"
                target="_blank"
                rel="noreferrer"
                className="inline-flex items-center gap-1.5 px-3 py-1.5 bg-slate-800 hover:bg-slate-700 text-sky-400 rounded-lg text-xs font-semibold border border-slate-700 transition shrink-0"
              >
                Kite Developer Console
                <ExternalLink size={13} />
              </a>
            </div>
          </div>

          <div className="p-4 rounded-xl bg-amber-500/10 border border-amber-500/20 text-xs text-amber-300 flex items-start gap-2.5">
            <AlertTriangle size={18} className="shrink-0 mt-0.5" />
            <div>
              <strong>Note regarding Kite Connect Subscription:</strong> Zerodha charges ₹2,000/month for active Kite Connect API access. Ensure your subscription is active on <a href="https://developers.kite.trade" target="_blank" rel="noreferrer" className="underline font-bold text-amber-200">developers.kite.trade</a> before attempting OAuth authorization.
            </div>
          </div>

          {/* Step-by-Step Cards */}
          <div className="grid grid-cols-1 gap-4">
            {/* Step 1 */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">1</span>
                Login to Kite Developer Console
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                Open <a href="https://developers.kite.trade" target="_blank" rel="noreferrer" className="text-sky-400 underline font-semibold">developers.kite.trade</a> and log in with your Kite developer account credentials.
              </p>
            </div>

            {/* Step 2 */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">2</span>
                Create New App
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                Click <strong>"Create New App"</strong>:
              </p>
              <ul className="list-disc list-inside text-xs text-slate-300 space-y-1 pl-9">
                <li>App Type: <strong>Connect</strong></li>
                <li>App Name: <code className="text-sky-300 bg-slate-950 px-1 rounded">Algo Trading Platform</code></li>
                <li>Zerodha Client ID: Your 6-character Kite User ID (e.g. <code className="text-sky-300 bg-slate-950 px-1 rounded">AB1234</code>)</li>
              </ul>
            </div>

            {/* Step 3 - Redirect URL */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-amber-500/30 space-y-3">
              <div className="flex items-center gap-2 text-amber-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-amber-500/20 flex items-center justify-center text-[11px]">3</span>
                Set Redirect URL
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                In the Kite app form, set the <strong>"Redirect URL"</strong> to:
              </p>
              <div className="ml-7 flex items-center gap-2 p-2.5 rounded-lg bg-slate-950 border border-slate-800">
                <code className="text-xs font-mono text-emerald-400 flex-1 truncate">{redirectUrl}</code>
                <button
                  onClick={() => copyToClipboard(redirectUrl, 'redirect')}
                  className="flex items-center gap-1 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 text-xs font-semibold transition"
                >
                  {copiedText === 'redirect' ? <Check size={13} className="text-emerald-400" /> : <Copy size={13} />}
                  {copiedText === 'redirect' ? 'Copied' : 'Copy URL'}
                </button>
              </div>
            </div>

            {/* Step 4 */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">4</span>
                Copy API Key &amp; API Secret
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                Copy your <strong>api_key</strong> and <strong>api_secret</strong> from the app overview page.
              </p>
            </div>

            {/* Step 5 - Daily Token Renewal */}
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <span className="w-5 h-5 rounded-full bg-sky-500/20 flex items-center justify-center text-[11px]">5</span>
                Daily Morning Session Token Renewal (SEBI Requirement)
              </div>
              <p className="text-xs text-slate-300 leading-relaxed pl-7">
                Per Indian regulatory rules, Zerodha Kite access tokens expire daily at 06:00 AM IST. Each morning before trading hours (09:15 AM), simply visit the <Link to="/brokers" className="text-sky-400 underline font-semibold">Brokers</Link> page and click <strong>"Log In / Authorize"</strong> once to refresh your session for the trading day.
              </p>
            </div>
          </div>
        </div>
      )}

      {/* TAB 3: MOCK SIMULATOR */}
      {activeTab === 'mock' && (
        <div className="space-y-6">
          <div className="p-4 rounded-xl bg-slate-900 border border-slate-800">
            <h2 className="text-base font-bold text-white flex items-center gap-2">
              Mock Simulator (Zero-Setup Paper Trading)
              <span className="px-2 py-0.5 rounded text-[10px] font-bold bg-emerald-500/20 text-emerald-300 border border-emerald-500/30">
                Instant Access
              </span>
            </h2>
            <p className="text-xs text-slate-400 mt-0.5">
              Built-in high-fidelity Indian equity exchange simulator. Ideal for scenario testing, strategy backtesting, and paper execution.
            </p>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-3 gap-4">
            <div className="p-4 rounded-xl bg-slate-900/60 border border-slate-800 space-y-1">
              <p className="text-xs font-semibold text-slate-400">Virtual Capital</p>
              <p className="text-xl font-bold text-emerald-400">₹5,00,000</p>
              <p className="text-[11px] text-slate-500">Ready for simulated equity orders</p>
            </div>
            <div className="p-4 rounded-xl bg-slate-900/60 border border-slate-800 space-y-1">
              <p className="text-xs font-semibold text-slate-400">Execution Speed</p>
              <p className="text-xl font-bold text-sky-400">&lt; 10 ms</p>
              <p className="text-[11px] text-slate-500">In-memory order book simulation</p>
            </div>
            <div className="p-4 rounded-xl bg-slate-900/60 border border-slate-800 space-y-1">
              <p className="text-xs font-semibold text-slate-400">Credentials Required</p>
              <p className="text-xl font-bold text-purple-400">None</p>
              <p className="text-[11px] text-slate-500">Pre-filled sandbox credentials</p>
            </div>
          </div>

          <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-3">
            <h3 className="text-sm font-bold text-white">How to Activate Mock Simulator:</h3>
            <ol className="list-decimal list-inside text-xs text-slate-300 space-y-2 pl-2">
              <li>Go to <Link to="/brokers" className="text-sky-400 underline font-semibold">Brokers &amp; Accounts</Link>.</li>
              <li>Click <strong>"Connect New Broker"</strong>.</li>
              <li>The form defaults to <strong>Mock Simulator (Mock)</strong> with pre-filled test keys.</li>
              <li>Click <strong>"Connect Broker"</strong>.</li>
              <li>The connection is created and authenticated instantly with ₹5,00,000 allocated funds!</li>
            </ol>
          </div>
        </div>
      )}

      {/* TAB 4: DOCKER & DATABASE */}
      {activeTab === 'docker' && (
        <div className="space-y-6">
          <div className="p-4 rounded-xl bg-slate-900 border border-slate-800">
            <h2 className="text-base font-bold text-white flex items-center gap-2">
              Docker Deployment &amp; Automatic Database Seeding
              <span className="px-2 py-0.5 rounded text-[10px] font-bold bg-blue-500/20 text-blue-300 border border-blue-500/30">
                Production Ready
              </span>
            </h2>
            <p className="text-xs text-slate-400 mt-0.5">
              Zero manual database setup. Every time the Docker container starts, PostgreSQL tables, roles, broker providers, and default accounts are automatically seeded.
            </p>
          </div>

          <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-3">
            <div className="flex items-center gap-2 text-xs font-bold uppercase tracking-wider text-sky-400">
              <Terminal size={15} />
              1-Command Docker Startup
            </div>
            <div className="flex items-center justify-between p-3 rounded-lg bg-slate-950 border border-slate-800">
              <code className="text-xs font-mono text-sky-300">docker compose up -d --build</code>
              <button
                onClick={() => copyToClipboard('docker compose up -d --build', 'docker')}
                className="flex items-center gap-1 px-2.5 py-1 rounded bg-slate-800 hover:bg-slate-700 text-slate-200 text-xs font-semibold transition"
              >
                {copiedText === 'docker' ? <Check size={13} className="text-emerald-400" /> : <Copy size={13} />}
                {copiedText === 'docker' ? 'Copied' : 'Copy'}
              </button>
            </div>
            <p className="text-xs text-slate-400">
              This launches PostgreSQL 17 on port 5432, .NET 10 API on port 5000, Execution Worker, and React Nginx Frontend on port 80.
            </p>
          </div>

          <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-3">
            <h3 className="text-sm font-bold text-white">Default Auto-Seeded Data:</h3>
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 text-xs">
              <div className="p-3 rounded-lg bg-slate-950 border border-slate-800/80 space-y-1">
                <p className="font-bold text-sky-400">Pre-Configured Demo Account</p>
                <p className="text-slate-300">Email: <code className="text-amber-300">trader1@example.com</code></p>
                <p className="text-slate-300">Password: <code className="text-amber-300">Password123!</code></p>
                <p className="text-[11px] text-slate-500">Auto-created with ₹5,00,000 mock funds and User role.</p>
              </div>

              <div className="p-3 rounded-lg bg-slate-950 border border-slate-800/80 space-y-1">
                <p className="font-bold text-emerald-400">Supported Broker Providers</p>
                <p className="text-slate-300">• Mock Simulator (Instant Paper)</p>
                <p className="text-slate-300">• Upstox (v2 Dialog OAuth)</p>
                <p className="text-slate-300">• Zerodha (Kite Connect 3.0)</p>
                <p className="text-[11px] text-slate-500">Seeded in table with all API endpoints.</p>
              </div>

              <div className="p-3 rounded-lg bg-slate-950 border border-slate-800/80 space-y-1">
                <p className="font-bold text-purple-400">Top Indian Equities (NSE)</p>
                <p className="text-slate-300">RELIANCE, TCS, INFY, HDFCBANK, ICICIBANK, SBIN, TATAMOTORS, BHARTIARTL</p>
                <p className="text-[11px] text-slate-500">Pre-seeded with NSE tokens and tick sizes.</p>
              </div>

              <div className="p-3 rounded-lg bg-slate-950 border border-slate-800/80 space-y-1">
                <p className="font-bold text-rose-400">AES-256-GCM Encryption</p>
                <p className="text-slate-300">Master Key: Configured in environment</p>
                <p className="text-slate-300">All broker API keys and secrets encrypted at rest.</p>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* TAB 5: SAFETY GATE */}
      {activeTab === 'safety' && (
        <div className="space-y-6">
          <div className="p-4 rounded-xl bg-slate-900 border border-slate-800">
            <h2 className="text-base font-bold text-white flex items-center gap-2">
              Risk Engine &amp; 60-Second BUY Rejection Window
              <span className="px-2 py-0.5 rounded text-[10px] font-bold bg-rose-500/20 text-rose-300 border border-rose-500/30">
                Safety First
              </span>
            </h2>
            <p className="text-xs text-slate-400 mt-0.5">
              Protecting your capital with configurable approval countdowns, daily strategy caps, and automatic market-regime gates.
            </p>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-sky-400 text-xs font-bold uppercase tracking-wider">
                <Clock size={16} />
                60-Second BUY Rejection Window (Web + Telegram)
              </div>
              <p className="text-xs text-slate-300 leading-relaxed">
                Whenever an automated strategy triggers a <strong>BUY</strong> signal, the platform opens a 60-second approval window (configurable in <strong>Risk &amp; Strategy</strong>):
              </p>
              <ul className="list-disc list-inside text-xs text-slate-300 space-y-1 pl-2">
                <li>Tap <strong>&quot;Reject&quot;</strong> in the Web toast or <strong>❌ REJECT ORDER NOW</strong> in Telegram to cancel immediately.</li>
                <li>If <em>Auto-Execute on Timeout</em> is enabled, unrejected orders dispatch cleanly after the timer ends.</li>
              </ul>
            </div>

            <div className="p-5 rounded-xl bg-slate-900/60 border border-slate-800 space-y-2">
              <div className="flex items-center gap-2 text-rose-400 text-xs font-bold uppercase tracking-wider">
                <ShieldCheck size={16} />
                Automated Safety Gates &amp; Daily Limits
              </div>
              <ul className="list-disc list-inside text-xs text-slate-300 space-y-1 pl-2">
                <li><strong>NIFTY 50 Regime Gate:</strong> Pauses new Intraday longs automatically when NIFTY turns Bearish.</li>
                <li><strong>Strategy Daily Caps:</strong> Enable/disable and cap daily orders per strategy (21-EMA, 5m ORB, Strong Buy).</li>
                <li><strong>Zero Duplicate Orders:</strong> Never places both Stock and Option on the same symbol in a day.</li>
                <li><strong>Reset Safe Defaults &amp; Password:</strong> Available anytime in <strong>Risk &amp; Strategy</strong>.</li>
              </ul>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
