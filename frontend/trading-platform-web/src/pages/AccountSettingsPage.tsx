import React, { useState, useEffect } from 'react';
import { useSearchParams } from 'react-router-dom';
import { 
  ShieldAlert, 
  Clock, 
  AlertTriangle, 
  CheckCircle2, 
  Save, 
  Power,
  Info,
  TrendingUp,
  Briefcase,
  Layers,
  ArrowRightLeft,
  XCircle,
  Send
} from 'lucide-react';
import { apiClient } from '../api/client';
import type { ApiResponse, TradingAccountDto, AccountConfigurationDto, TradingMode } from '../types';

export const AccountSettingsPage: React.FC = () => {
  const [searchParams] = useSearchParams();
  const requestedAccountId = searchParams.get('accountId');

  const [accounts, setAccounts] = useState<TradingAccountDto[]>([]);
  const [selectedAccountId, setSelectedAccountId] = useState<string>('');
  const [showModeModal, setShowModeModal] = useState(false);
  const [isTogglingMode, setIsTogglingMode] = useState(false);
  const [telegramMsg, setTelegramMsg] = useState('🔔 StrikeSutra Alert: Telegram push notifications are active.');
  const [telegramTarget, setTelegramTarget] = useState<'dm' | 'group'>('dm');
  const [isSendingTelegram, setIsSendingTelegram] = useState(false);
  const [telegramStatus, setTelegramStatus] = useState<string | null>(null);
  const [telegramConnected, setTelegramConnected] = useState(false);
  const [telegramUsername, setTelegramUsername] = useState<string | null>(null);
  const [telegramLinkUrl, setTelegramLinkUrl] = useState<string | null>(null);
  const [isLinkingTelegram, setIsLinkingTelegram] = useState(false);
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [isChangingPwd, setIsChangingPwd] = useState(false);
  const [pwdStatus, setPwdStatus] = useState<{ ok: boolean; msg: string } | null>(null);

  const [config, setConfig] = useState<AccountConfigurationDto>({
    maxCapitalAllocation: 500000,
    maxOrderValue: 100000,
    maxPositions: 5,
    maxRiskPerTradePercent: 2.0,
    dailyLossLimit: 10000,
    maxExposurePerStockPercent: 25.0,
    maxTradesPerDay: 20,
    stopLossRequired: true,
    approvalDurationSeconds: 60,
    autoExecuteOnTimeout: true,
    killSwitchActive: false,
    tradingScheduleStart: '09:15:00',
    tradingScheduleEnd: '15:30:00',
    intradaySquareOffTime: '15:15:00',
    allowedTradingSegment: 'Both',
    intradayMinVolume: 20000,
    intradayStopLossPercent: 2.0,
    intradayTargetPercent: 5.0,
    intradayMaxCapitalAllocation: 500000,
    intradayMaxOrderValue: 50000,
    intradayDailyLossLimit: 10000,
    intradayMaxPositions: 5,
    intradayFoOnly: true,
    intradayMinPrice: 300,
    intradayTimeWindowEnabled: true,
    enableEma21AutoOrders: true,
    ema21MaxOrdersPerDay: 3,
    enableOrb5mAutoOrders: true,
    orb5mMaxOrdersPerDay: 4,
    enableStrongBuyAutoOrders: true,
    strongBuyMaxOrdersPerDay: 2,
    intradayInstrumentMode: 'Auto',
    deliveryMinVolume: 50000,
    deliveryStopLossPercent: 4.0,
    deliveryTargetPercent: 10.0,
    deliveryMaxCapitalAllocation: 500000,
    deliveryMaxOrderValue: 100000,
    deliveryDailyLossLimit: 20000,
    deliveryMaxPositions: 10,
  });

  const [isLoading, setIsLoading] = useState(true);
  const [isSaving, setIsSaving] = useState(false);
  const [successMsg, setSuccessMsg] = useState<string | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const fetchAccounts = async () => {
    setIsLoading(true);
    try {
      const res = await apiClient.get<ApiResponse<TradingAccountDto[]>>('/trading-accounts');
      if (res.data.success && res.data.data) {
        setAccounts(res.data.data);
        const match = requestedAccountId 
          ? res.data.data.find(a => a.id === requestedAccountId) 
          : res.data.data[0];
        
        if (match) {
          setSelectedAccountId(match.id);
          const c = match.configuration;
          if (c) {
            setConfig(prev => ({
              ...prev,
              ...c,
              allowedTradingSegment: c.allowedTradingSegment || 'Both',
              intradayMinVolume: c.intradayMinVolume ?? 20000,
              intradayStopLossPercent: c.intradayStopLossPercent ?? 2.0,
              intradayTargetPercent: c.intradayTargetPercent ?? 5.0,
              intradayMaxCapitalAllocation: c.intradayMaxCapitalAllocation ?? 500000,
              intradayMaxOrderValue: c.intradayMaxOrderValue ?? 50000,
              intradayDailyLossLimit: c.intradayDailyLossLimit ?? 10000,
              intradayMaxPositions: c.intradayMaxPositions ?? 5,
              intradayFoOnly: c.intradayFoOnly ?? true,
              intradayMinPrice: c.intradayMinPrice ?? 300,
              intradayTimeWindowEnabled: c.intradayTimeWindowEnabled ?? true,
              enableEma21AutoOrders: c.enableEma21AutoOrders ?? true,
              ema21MaxOrdersPerDay: c.ema21MaxOrdersPerDay ?? 3,
              enableOrb5mAutoOrders: c.enableOrb5mAutoOrders ?? true,
              orb5mMaxOrdersPerDay: c.orb5mMaxOrdersPerDay ?? 4,
              enableStrongBuyAutoOrders: c.enableStrongBuyAutoOrders ?? true,
              strongBuyMaxOrdersPerDay: c.strongBuyMaxOrdersPerDay ?? 2,
              intradayInstrumentMode: c.intradayInstrumentMode || 'Auto',
              deliveryMinVolume: c.deliveryMinVolume ?? 50000,
              deliveryStopLossPercent: c.deliveryStopLossPercent ?? 4.0,
              deliveryTargetPercent: c.deliveryTargetPercent ?? 10.0,
              deliveryMaxCapitalAllocation: c.deliveryMaxCapitalAllocation ?? 500000,
              deliveryMaxOrderValue: c.deliveryMaxOrderValue ?? 100000,
              deliveryDailyLossLimit: c.deliveryDailyLossLimit ?? 20000,
              deliveryMaxPositions: c.deliveryMaxPositions ?? 10,
            }));
          }
        }
      }
    } catch (err: any) {
      setErrorMsg('Failed to load trading accounts.');
    } finally {
      setIsLoading(false);
    }
    try {
      const tgRes = await apiClient.get<ApiResponse<{ connected: boolean; telegramUsername?: string }>>('/notifications/telegram-status');
      if (tgRes.data.success && tgRes.data.data) {
        setTelegramConnected(tgRes.data.data.connected);
        setTelegramUsername(tgRes.data.data.telegramUsername || null);
      }
    } catch { /* non-blocking */ }
  };

  useEffect(() => {
    fetchAccounts();
  }, []);

  const handleAccountChange = (id: string) => {
    setSelectedAccountId(id);
    const acc = accounts.find(a => a.id === id);
    const c = acc?.configuration;
    if (c) {
      setConfig(prev => ({
        ...prev,
        ...c,
        allowedTradingSegment: c.allowedTradingSegment || 'Both',
        intradayMinVolume: c.intradayMinVolume ?? 20000,
        intradayStopLossPercent: c.intradayStopLossPercent ?? 2.0,
        intradayTargetPercent: c.intradayTargetPercent ?? 5.0,
        intradayMaxCapitalAllocation: c.intradayMaxCapitalAllocation ?? 500000,
        intradayMaxOrderValue: c.intradayMaxOrderValue ?? 50000,
        intradayDailyLossLimit: c.intradayDailyLossLimit ?? 10000,
        intradayMaxPositions: c.intradayMaxPositions ?? 5,
        intradayFoOnly: c.intradayFoOnly ?? true,
        intradayMinPrice: c.intradayMinPrice ?? 300,
        intradayTimeWindowEnabled: c.intradayTimeWindowEnabled ?? true,
        deliveryMinVolume: c.deliveryMinVolume ?? 50000,
        deliveryStopLossPercent: c.deliveryStopLossPercent ?? 4.0,
        deliveryTargetPercent: c.deliveryTargetPercent ?? 10.0,
        deliveryMaxCapitalAllocation: c.deliveryMaxCapitalAllocation ?? 500000,
        deliveryMaxOrderValue: c.deliveryMaxOrderValue ?? 100000,
        deliveryDailyLossLimit: c.deliveryDailyLossLimit ?? 20000,
        deliveryMaxPositions: c.deliveryMaxPositions ?? 10,
      }));
    }
    setSuccessMsg(null);
    setErrorMsg(null);
  };

  const handleToggleTradingMode = async () => {
    if (!selectedAccount) return;
    setIsTogglingMode(true);
    setSuccessMsg(null);
    setErrorMsg(null);
    const targetMode: TradingMode = selectedAccount.tradingMode === 'Live' ? 'Paper' : 'Live';

    try {
      const res = await apiClient.post<ApiResponse<TradingAccountDto>>(
        `/trading-accounts/${selectedAccount.id}/toggle-mode`,
        { tradingMode: targetMode }
      );
      if (res.data.success && res.data.data) {
        setSuccessMsg(`Trading mode successfully switched to ${targetMode}.`);
        setShowModeModal(false);
        await fetchAccounts();
      } else {
        setErrorMsg(res.data.message || 'Failed to toggle trading mode.');
      }
    } catch (err: any) {
      setErrorMsg(err.response?.data?.message || 'Failed to switch trading mode.');
    } finally {
      setIsTogglingMode(false);
    }
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedAccountId) return;
    setIsSaving(true);
    setSuccessMsg(null);
    setErrorMsg(null);

    try {
      const res = await apiClient.put<ApiResponse<AccountConfigurationDto>>(
        `/trading-accounts/${selectedAccountId}/configuration`,
        config
      );
      if (res.data.success && res.data.data) {
        const d = res.data.data;
        setConfig(prev => ({
          ...prev,
          ...d,
          allowedTradingSegment: d.allowedTradingSegment || 'Both',
          intradayMinVolume: d.intradayMinVolume ?? 100000,
          intradayStopLossPercent: d.intradayStopLossPercent ?? 1.5,
          intradayTargetPercent: d.intradayTargetPercent ?? 3.0,
          intradayMaxCapitalAllocation: d.intradayMaxCapitalAllocation ?? 200000,
          intradayMaxOrderValue: d.intradayMaxOrderValue ?? 40000,
          intradayDailyLossLimit: d.intradayDailyLossLimit ?? 5000,
          intradayMaxPositions: d.intradayMaxPositions ?? 4,
          intradayFoOnly: d.intradayFoOnly ?? true,
          intradayMinPrice: d.intradayMinPrice ?? 300,
          intradayTimeWindowEnabled: d.intradayTimeWindowEnabled ?? true,
          enableEma21AutoOrders: d.enableEma21AutoOrders ?? true,
          ema21MaxOrdersPerDay: d.ema21MaxOrdersPerDay ?? 3,
          enableOrb5mAutoOrders: d.enableOrb5mAutoOrders ?? true,
          orb5mMaxOrdersPerDay: d.orb5mMaxOrdersPerDay ?? 4,
          enableStrongBuyAutoOrders: d.enableStrongBuyAutoOrders ?? true,
          strongBuyMaxOrdersPerDay: d.strongBuyMaxOrdersPerDay ?? 2,
          intradayInstrumentMode: d.intradayInstrumentMode || 'Auto',
          deliveryMinVolume: d.deliveryMinVolume ?? 100000,
          deliveryStopLossPercent: d.deliveryStopLossPercent ?? 4.0,
          deliveryTargetPercent: d.deliveryTargetPercent ?? 10.0,
          deliveryMaxCapitalAllocation: d.deliveryMaxCapitalAllocation ?? 500000,
          deliveryMaxOrderValue: d.deliveryMaxOrderValue ?? 75000,
          deliveryDailyLossLimit: d.deliveryDailyLossLimit ?? 15000,
          deliveryMaxPositions: d.deliveryMaxPositions ?? 8,
        }));
        setSuccessMsg('All Intraday, Delivery, and Safety configurations saved successfully.');
      } else {
        setErrorMsg(res.data.message || 'Failed to update configuration.');
      }
    } catch (err: any) {
      setErrorMsg(
        err.response?.data?.message ||
        err.response?.data?.errors?.[0] ||
        'Failed to save configuration.'
      );
    } finally {
      setIsSaving(false);
    }
  };

  const handleConnectTelegram = async () => {
    setIsLinkingTelegram(true);
    setTelegramStatus(null);
    try {
      const res = await apiClient.post<ApiResponse<{ linkUrl: string; expiresInMinutes: number }>>('/notifications/telegram-link');
      if (res.data.success && res.data.data?.linkUrl) {
        setTelegramLinkUrl(res.data.data.linkUrl);
        window.open(res.data.data.linkUrl, '_blank', 'noopener,noreferrer');
        setTelegramStatus('🔗 Opened @Strikesutra_bot in Telegram — tap Start to finish linking your personal account.');
      }
    } catch (err: any) {
      setTelegramStatus(err.response?.data?.message || 'Failed to generate Telegram link.');
    } finally {
      setIsLinkingTelegram(false);
    }
  };

  const handleResetSafeDefaults = (scope: 'intraday' | 'delivery' | 'all') => {
    setConfig((prev) => ({
      ...prev,
      ...(scope === 'intraday' || scope === 'all'
        ? {
            intradayMinVolume: 100000,
            intradayStopLossPercent: 1.5,
            intradayTargetPercent: 3.0,
            intradayMaxCapitalAllocation: 200000,
            intradayMaxOrderValue: 40000,
            intradayDailyLossLimit: 5000,
            intradayMaxPositions: 4,
            intradayFoOnly: true,
            intradayMinPrice: 300,
            intradayTimeWindowEnabled: true,
            enableEma21AutoOrders: true,
            ema21MaxOrdersPerDay: 3,
            enableOrb5mAutoOrders: true,
            orb5mMaxOrdersPerDay: 4,
            enableStrongBuyAutoOrders: true,
            strongBuyMaxOrdersPerDay: 2,
            intradayInstrumentMode: 'Auto',
          }
        : {}),
      ...(scope === 'delivery' || scope === 'all'
        ? {
            deliveryMinVolume: 100000,
            deliveryStopLossPercent: 4.0,
            deliveryTargetPercent: 10.0,
            deliveryMaxCapitalAllocation: 500000,
            deliveryMaxOrderValue: 75000,
            deliveryDailyLossLimit: 15000,
            deliveryMaxPositions: 8,
          }
        : {}),
      ...(scope === 'all'
        ? {
            maxRiskPerTradePercent: 1.0,
            stopLossRequired: true,
            approvalDurationSeconds: 60,
          }
        : {}),
    }));
    setSuccessMsg(
      `Loaded recommended safe ${scope === 'all' ? 'Intraday + Delivery' : scope} defaults. Click "Save All Intraday & Delivery Rules" to apply.`
    );
  };

  const handleChangePassword = async (e: React.FormEvent) => {
    e.preventDefault();
    setPwdStatus(null);
    if (!currentPassword || newPassword.length < 8) {
      setPwdStatus({ ok: false, msg: 'Enter your current password and a new password (min 8 chars).' });
      return;
    }
    if (newPassword !== confirmPassword) {
      setPwdStatus({ ok: false, msg: 'New password and confirmation do not match.' });
      return;
    }
    setIsChangingPwd(true);
    try {
      const res = await apiClient.post<ApiResponse<boolean>>('/auth/change-password', {
        currentPassword,
        newPassword,
      });
      if (res.data.success) {
        setPwdStatus({ ok: true, msg: '✅ Password changed successfully.' });
        setCurrentPassword('');
        setNewPassword('');
        setConfirmPassword('');
      } else {
        setPwdStatus({ ok: false, msg: res.data.message || 'Failed to change password.' });
      }
    } catch (err: any) {
      setPwdStatus({ ok: false, msg: err.response?.data?.message || 'Failed to change password.' });
    } finally {
      setIsChangingPwd(false);
    }
  };

  const handleSendTelegram = async () => {
    if (!telegramMsg.trim()) return;
    setIsSendingTelegram(true);
    setTelegramStatus(null);
    try {
      const res = await apiClient.post<ApiResponse<boolean>>('/notifications/send-telegram', {
        message: telegramMsg.trim(),
        target: telegramTarget,
      });
      setTelegramStatus(
        res.data.success
          ? telegramTarget === 'group'
            ? '✅ Alert posted to the StrikeSutra Signal Group.'
            : '✅ Alert delivered to your @Strikesutra_bot DM (Mobile & Desktop).'
          : 'Failed to dispatch alert.'
      );
    } catch (err: any) {
      setTelegramStatus(err.response?.data?.message || 'Failed to send Telegram alert.');
    } finally {
      setIsSendingTelegram(false);
    }
  };

  const selectedAccount = accounts.find(a => a.id === selectedAccountId);

  if (isLoading) {
    return (
      <div className="py-20 text-center text-slate-400">
        <div className="w-8 h-8 border-2 border-sky-500 border-t-transparent rounded-full animate-spin mx-auto mb-3" />
        <p className="text-xs">Loading account risk profiles...</p>
      </div>
    );
  }

  const isIntradayActive = config.allowedTradingSegment === 'Both' || config.allowedTradingSegment === 'Intraday';
  const isDeliveryActive = config.allowedTradingSegment === 'Both' || config.allowedTradingSegment === 'Delivery';

  return (
    <div className="space-y-6 max-w-5xl mx-auto pb-16">
      {/* Page Header */}
      <div className="flex flex-col sm:flex-row sm:items-center sm:justify-between gap-4">
        <div>
          <h1 className="text-2xl sm:text-3xl font-extrabold text-white tracking-tight">
            Risk &amp; Execution Configuration
          </h1>
          <p className="text-xs sm:text-sm text-slate-400 mt-0.5">
            Independent parameters for <strong>Intraday (MIS)</strong> &amp; <strong>Delivery (CNC)</strong>, Segment Selection, and Approval Timeouts
          </p>
        </div>

        {accounts.length > 0 && (
          <div className="flex items-center gap-2">
            <label className="text-xs font-semibold text-slate-400 uppercase">Account:</label>
            <select
              value={selectedAccountId}
              onChange={(e) => handleAccountChange(e.target.value)}
              className="px-3 py-1.5 bg-slate-900 border border-slate-700 rounded-lg text-slate-100 text-xs font-medium focus:outline-none focus:ring-2 focus:ring-sky-500"
            >
              {accounts.map(a => (
                <option key={a.id} value={a.id}>
                  {a.accountName} ({a.tradingMode})
                </option>
              ))}
            </select>
          </div>
        )}
      </div>

      {successMsg && (
        <div className="p-4 rounded-xl bg-emerald-500/10 border border-emerald-500/30 text-emerald-400 text-sm flex items-center gap-2">
          <CheckCircle2 size={18} />
          <span>{successMsg}</span>
        </div>
      )}

      {errorMsg && (
        <div className="p-4 rounded-xl bg-rose-500/10 border border-rose-500/30 text-rose-400 text-sm flex items-center gap-2">
          <AlertTriangle size={18} />
          <span>{errorMsg}</span>
        </div>
      )}

      {/* Trading Mode Banner & Quick Toggle (Paper vs Live) */}
      <div className={`p-4 rounded-xl border flex flex-col sm:flex-row sm:items-center justify-between gap-4 ${
        selectedAccount?.tradingMode === 'Live'
          ? 'bg-rose-950/30 border-rose-600/40'
          : 'bg-emerald-950/20 border-emerald-600/30'
      }`}>
        <div className="flex items-center gap-3">
          <div className={`w-3 h-3 rounded-full animate-ping ${
            selectedAccount?.tradingMode === 'Live' ? 'bg-rose-500' : 'bg-emerald-500'
          }`} />
          <div>
            <div className="flex items-center gap-2">
              <span className="text-xs font-bold uppercase tracking-wider text-slate-400">Current Execution Mode:</span>
              <span className={`text-xs font-extrabold px-2 py-0.5 rounded-full ${
                selectedAccount?.tradingMode === 'Live'
                  ? 'bg-rose-500/20 text-rose-300 border border-rose-500/40'
                  : 'bg-emerald-500/20 text-emerald-300 border border-emerald-500/40'
              }`}>
                {selectedAccount?.tradingMode === 'Live' ? 'LIVE TRADING (Real Capital)' : 'PAPER TRADING (Simulated)'}
              </span>
            </div>
            <p className="text-[11px] text-slate-400 mt-0.5">
              {selectedAccount?.tradingMode === 'Live'
                ? 'Live orders will be submitted to your configured broker (Zerodha Kite).'
                : 'Safe simulation: Trades execute virtually with instant zero-capital settlement.'}
            </p>
          </div>
        </div>

        <button
          type="button"
          onClick={() => setShowModeModal(true)}
          className={`px-3.5 py-2 rounded-lg text-xs font-bold transition flex items-center gap-1.5 self-start sm:self-center ${
            selectedAccount?.tradingMode === 'Live'
              ? 'bg-emerald-600 hover:bg-emerald-500 text-white'
              : 'bg-amber-600 hover:bg-amber-500 text-white'
          }`}
        >
          <ArrowRightLeft size={14} />
          {selectedAccount?.tradingMode === 'Live' ? 'Switch to Paper Trading' : 'Switch to Live Trading'}
        </button>
      </div>

      <form onSubmit={handleSave} className="space-y-6">
        {/* Section 1: Today's Trading Focus & Segment Selector */}
        <div className="bg-slate-900 border border-slate-800 rounded-xl p-5 shadow-sm space-y-4">
          <div className="flex items-center gap-2.5 pb-3 border-b border-slate-800">
            <Layers size={20} className="text-sky-400" />
            <div>
              <h3 className="text-sm font-bold text-white uppercase tracking-wider">
                Select Today's Active Segment: Intraday, Delivery, or Both
              </h3>
              <p className="text-xs text-slate-400 mt-0.5">
                Controls which trade types our algorithmic scanners and AI advisor will execute today
              </p>
            </div>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 pt-1">
            {[
              { id: 'Both', label: 'Both (Intraday + Delivery)', badge: 'Recommended', desc: 'Scan & trade MIS intraday setups + CNC delivery accumulation' },
              { id: 'Intraday', label: 'Intraday Only (MIS)', badge: 'Auto Square-off 15:15', desc: 'Strictly same-day trades; never held overnight' },
              { id: 'Delivery', label: 'Delivery Only (CNC)', badge: 'Swing / Holdings', desc: 'Cash-and-carry swing trades & dip accumulation with overnight hold' }
            ].map(seg => (
              <label
                key={seg.id}
                className={`p-3.5 rounded-xl border cursor-pointer transition flex flex-col justify-between ${
                  config.allowedTradingSegment === seg.id
                    ? 'bg-sky-500/10 border-sky-500 text-white shadow-lg shadow-sky-500/10 ring-1 ring-sky-500'
                    : 'bg-slate-950 border-slate-800 text-slate-400 hover:border-slate-700'
                }`}
              >
                <div>
                  <div className="flex items-center justify-between mb-1.5">
                    <span className="text-xs font-bold text-slate-100">{seg.label}</span>
                    <input
                      type="radio"
                      name="allowedTradingSegment"
                      value={seg.id}
                      checked={config.allowedTradingSegment === seg.id}
                      onChange={() => setConfig({ ...config, allowedTradingSegment: seg.id as any })}
                      className="accent-sky-500 w-4 h-4"
                    />
                  </div>
                  <span className={`inline-block px-1.5 py-0.5 rounded text-[10px] font-bold mb-2 ${
                    config.allowedTradingSegment === seg.id ? 'bg-sky-500/20 text-sky-300' : 'bg-slate-800 text-slate-400'
                  }`}>
                    {seg.badge}
                  </span>
                </div>
                <p className="text-[11px] text-slate-400">{seg.desc}</p>
              </label>
            ))}
          </div>
        </div>

        {/* Section 2: SEPARATE CONFIGURATIONS FOR INTRADAY (MIS) */}
        <div className={`rounded-xl border p-5 shadow-sm space-y-4 transition ${
          isIntradayActive
            ? 'bg-slate-900 border-sky-500/40 ring-1 ring-sky-500/20'
            : 'bg-slate-900/60 border-slate-800 opacity-60'
        }`}>
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2 pb-3 border-b border-slate-800">
            <div className="flex items-center gap-2.5">
              <div className="p-2 rounded-lg bg-sky-500/20 text-sky-400 border border-sky-500/30">
                <TrendingUp size={18} />
              </div>
              <div>
                <div className="flex items-center gap-2">
                  <h3 className="text-sm font-extrabold text-white uppercase tracking-wider">
                    Intraday (MIS) Configurations
                  </h3>
                  <span className={`px-2 py-0.5 rounded text-[10px] font-extrabold ${
                    isIntradayActive
                      ? 'bg-emerald-500/20 text-emerald-300 border border-emerald-500/40'
                      : 'bg-slate-800 text-slate-500'
                  }`}>
                    {isIntradayActive ? 'ACTIVE TODAY' : 'PAUSED TODAY'}
                  </span>
                </div>
                <p className="text-xs text-slate-400 mt-0.5">
                  Applied to intraday breakouts, 21-EMA pullbacks, and momentum setups. Auto square-off at 15:15 IST.
                </p>
              </div>
            </div>
            <span className="text-xs font-mono font-bold text-sky-400 bg-sky-950/60 px-2.5 py-1 rounded border border-sky-800/40 self-start sm:self-center">
              Segment: MIS
            </span>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-4 gap-4 pt-1">
            {/* 1. Volume */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                1) Minimum Volume
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.intradayMinVolume ?? 20000}
                onChange={(e) => setConfig({ ...config, intradayMinVolume: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-sky-500 font-mono"
                placeholder="20000"
              />
              <p className="text-[11px] text-slate-400 mt-1">Default: <strong>20,000</strong></p>
            </div>

            {/* 2. Stop Loss % */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                2) Stop Loss (%)
              </label>
              <input
                type="number"
                min={0.1}
                max={50}
                step="any"
                value={config.intradayStopLossPercent ?? 2.0}
                onChange={(e) => setConfig({ ...config, intradayStopLossPercent: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-sky-500 font-mono"
                placeholder="2.0"
              />
              <p className="text-[11px] text-slate-400 mt-1">Default: <strong>2%</strong></p>
            </div>

            {/* 3. Target % */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                3) Target (%)
              </label>
              <input
                type="number"
                min={0.1}
                max={100}
                step="any"
                value={config.intradayTargetPercent ?? 5.0}
                onChange={(e) => setConfig({ ...config, intradayTargetPercent: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-sky-500 font-mono"
                placeholder="5.0"
              />
              <p className="text-[11px] text-slate-400 mt-1">Default: <strong>5%</strong></p>
            </div>

            {/* 4. Max Capital Allocation */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                4) Max Capital Allocation (₹)
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.intradayMaxCapitalAllocation ?? 500000}
                onChange={(e) => setConfig({ ...config, intradayMaxCapitalAllocation: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-sky-500 font-mono"
                placeholder="500000"
              />
              <p className="text-[11px] text-slate-400 mt-1">Total Intraday Fund Pool</p>
            </div>

            {/* 5. Max Single Order Value */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                5) Max Single Order Value (₹)
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.intradayMaxOrderValue ?? 50000}
                onChange={(e) => setConfig({ ...config, intradayMaxOrderValue: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-sky-500 font-mono"
                placeholder="50000"
              />
              <p className="text-[11px] text-slate-400 mt-1">Max per single MIS order</p>
            </div>

            {/* 6. Daily Loss Limit */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                6) Daily Loss Limit (₹)
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.intradayDailyLossLimit ?? 10000}
                onChange={(e) => setConfig({ ...config, intradayDailyLossLimit: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-sky-500 font-mono"
                placeholder="10000"
              />
              <p className="text-[11px] text-slate-400 mt-1">Intraday Drawdown Circuit</p>
            </div>

            {/* 7. Max Open Positions */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                7) Max Open Positions
              </label>
              <input
                type="number"
                min={1}
                max={50}
                step="any"
                value={config.intradayMaxPositions ?? 5}
                onChange={(e) => setConfig({ ...config, intradayMaxPositions: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-sky-500 font-mono"
                placeholder="5"
              />
              <p className="text-[11px] text-slate-400 mt-1">Max active intraday trades</p>
            </div>

            {/* 8. Min Equity Spot Price (₹) */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                8) Min Equity Spot Price (₹)
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.intradayMinPrice ?? 300}
                onChange={(e) => setConfig({ ...config, intradayMinPrice: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-sky-500 font-mono"
                placeholder="300"
              />
              <p className="text-[11px] text-slate-400 mt-1">Only scan stocks trading above ₹{config.intradayMinPrice ?? 300} (0 = no limit)</p>
            </div>

            {/* 9. F&O Stocks Only Toggle */}
            <div className="flex items-center justify-between p-3 rounded-lg bg-slate-950/70 border border-slate-800">
              <div>
                <p className="text-xs font-bold uppercase tracking-wider text-slate-200">F&amp;O Stocks Only</p>
                <p className="text-[11px] text-slate-400 mt-0.5">Restrict intraday scans to liquid NSE F&amp;O stocks</p>
              </div>
              <button
                type="button"
                onClick={() => setConfig({ ...config, intradayFoOnly: !(config.intradayFoOnly ?? true) })}
                className={`px-3 py-1.5 rounded-full text-xs font-bold transition ${
                  (config.intradayFoOnly ?? true)
                    ? 'bg-emerald-500/20 text-emerald-300 border border-emerald-500/40'
                    : 'bg-slate-800 text-slate-400 border border-slate-700'
                }`}
              >
                {(config.intradayFoOnly ?? true) ? 'ON' : 'OFF'}
              </button>
            </div>

            {/* 10. Momentum Time-of-Day Filter Toggle */}
            <div className="flex items-center justify-between p-3 rounded-lg bg-slate-950/70 border border-slate-800">
              <div>
                <p className="text-xs font-bold uppercase tracking-wider text-slate-200">Momentum Time Window</p>
                <p className="text-[11px] text-slate-400 mt-0.5">Only alert 09:30–11:15 &amp; 13:45–14:45 IST (skip lunch chop)</p>
              </div>
              <button
                type="button"
                onClick={() => setConfig({ ...config, intradayTimeWindowEnabled: !(config.intradayTimeWindowEnabled ?? true) })}
                className={`px-3 py-1.5 rounded-full text-xs font-bold transition ${
                  (config.intradayTimeWindowEnabled ?? true)
                    ? 'bg-emerald-500/20 text-emerald-300 border border-emerald-500/40'
                    : 'bg-slate-800 text-slate-400 border border-slate-700'
                }`}
              >
                {(config.intradayTimeWindowEnabled ?? true) ? 'ON' : 'OFF'}
              </button>
            </div>
          </div>
        </div>

        {/* Section 3: SEPARATE CONFIGURATIONS FOR DELIVERY (CNC) */}
        <div className={`rounded-xl border p-5 shadow-sm space-y-4 transition ${
          isDeliveryActive
            ? 'bg-slate-900 border-indigo-500/40 ring-1 ring-indigo-500/20'
            : 'bg-slate-900/60 border-slate-800 opacity-60'
        }`}>
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2 pb-3 border-b border-slate-800">
            <div className="flex items-center gap-2.5">
              <div className="p-2 rounded-lg bg-indigo-500/20 text-indigo-400 border border-indigo-500/30">
                <Briefcase size={18} />
              </div>
              <div>
                <div className="flex items-center gap-2">
                  <h3 className="text-sm font-extrabold text-white uppercase tracking-wider">
                    Delivery (CNC) Configurations
                  </h3>
                  <span className={`px-2 py-0.5 rounded text-[10px] font-extrabold ${
                    isDeliveryActive
                      ? 'bg-emerald-500/20 text-emerald-300 border border-emerald-500/40'
                      : 'bg-slate-800 text-slate-500'
                  }`}>
                    {isDeliveryActive ? 'ACTIVE TODAY' : 'PAUSED TODAY'}
                  </span>
                </div>
                <p className="text-xs text-slate-400 mt-0.5">
                  Applied to swing trading, dip accumulation on quality stocks, and overnight portfolio holdings.
                </p>
              </div>
            </div>
            <span className="text-xs font-mono font-bold text-indigo-400 bg-indigo-950/60 px-2.5 py-1 rounded border border-indigo-800/40 self-start sm:self-center">
              Segment: CNC
            </span>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 md:grid-cols-4 gap-4 pt-1">
            {/* 1. Volume */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                1) Minimum Volume
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.deliveryMinVolume ?? 50000}
                onChange={(e) => setConfig({ ...config, deliveryMinVolume: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500 font-mono"
                placeholder="50000"
              />
              <p className="text-[11px] text-slate-400 mt-1">Default: <strong>50,000</strong></p>
            </div>

            {/* 2. Stop Loss % */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                2) Stop Loss (%)
              </label>
              <input
                type="number"
                min={0.1}
                max={50}
                step="any"
                value={config.deliveryStopLossPercent ?? 4.0}
                onChange={(e) => setConfig({ ...config, deliveryStopLossPercent: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500 font-mono"
                placeholder="4.0"
              />
              <p className="text-[11px] text-slate-400 mt-1">Default: <strong>4%</strong></p>
            </div>

            {/* 3. Target % */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                3) Target (%)
              </label>
              <input
                type="number"
                min={0.1}
                max={100}
                step="any"
                value={config.deliveryTargetPercent ?? 10.0}
                onChange={(e) => setConfig({ ...config, deliveryTargetPercent: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500 font-mono"
                placeholder="10.0"
              />
              <p className="text-[11px] text-slate-400 mt-1">Default: <strong>10%</strong></p>
            </div>

            {/* 4. Max Capital Allocation */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                4) Max Capital Allocation (₹)
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.deliveryMaxCapitalAllocation ?? 500000}
                onChange={(e) => setConfig({ ...config, deliveryMaxCapitalAllocation: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500 font-mono"
                placeholder="500000"
              />
              <p className="text-[11px] text-slate-400 mt-1">Total Delivery Fund Pool</p>
            </div>

            {/* 5. Max Single Order Value */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                5) Max Single Order Value (₹)
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.deliveryMaxOrderValue ?? 100000}
                onChange={(e) => setConfig({ ...config, deliveryMaxOrderValue: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500 font-mono"
                placeholder="100000"
              />
              <p className="text-[11px] text-slate-400 mt-1">Max per delivery buy ticket</p>
            </div>

            {/* 6. Daily Loss Limit */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                6) Daily Loss Limit (₹)
              </label>
              <input
                type="number"
                min={0}
                step="any"
                value={config.deliveryDailyLossLimit ?? 20000}
                onChange={(e) => setConfig({ ...config, deliveryDailyLossLimit: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500 font-mono"
                placeholder="20000"
              />
              <p className="text-[11px] text-slate-400 mt-1">Portfolio Swing Circuit</p>
            </div>

            {/* 7. Max Open Positions */}
            <div>
              <label className="block text-xs font-semibold uppercase tracking-wider text-slate-300 mb-1">
                7) Max Open Positions
              </label>
              <input
                type="number"
                min={1}
                max={100}
                step="any"
                value={config.deliveryMaxPositions ?? 10}
                onChange={(e) => setConfig({ ...config, deliveryMaxPositions: e.target.value === '' ? 0 : Number(e.target.value) })}
                className="w-full px-3 py-2 bg-slate-950 border border-slate-700 rounded-lg text-slate-100 text-sm focus:outline-none focus:ring-2 focus:ring-indigo-500 font-mono"
                placeholder="10"
              />
              <p className="text-[11px] text-slate-400 mt-1">Max accumulated holdings</p>
            </div>
          </div>
        </div>

        {/* Section 4: BUY Signal Rejection Window & Execution Timeout */}
        <div className="bg-slate-900 border border-slate-800 rounded-xl p-5 shadow-sm space-y-4">
          <div className="flex items-center gap-2.5 pb-3 border-b border-slate-800">
            <Clock size={20} className="text-amber-400" />
            <div>
              <h3 className="text-sm font-bold text-white uppercase tracking-wider">
                BUY Signal Rejection Window &amp; Execution Timeout
              </h3>
              <p className="text-xs text-slate-400 mt-0.5">
                Critical window allowed for human trader to manually cancel/reject a generated BUY signal
              </p>
            </div>
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-5 pt-1">
            <div>
              <div className="flex items-center justify-between mb-1.5">
                <label className="text-xs font-semibold uppercase tracking-wider text-slate-300">
                  Rejection Window Duration (Seconds)
                </label>
                <span className="text-sm font-mono font-bold text-amber-400">
                  {config.approvalDurationSeconds}s
                </span>
              </div>
              <input
                type="range"
                min={1}
                max={30}
                step={1}
                value={config.approvalDurationSeconds}
                onChange={(e) => setConfig({ ...config, approvalDurationSeconds: Number(e.target.value) })}
                className="w-full accent-amber-400 h-2 bg-slate-950 rounded-lg cursor-pointer"
              />
              <p className="text-[11px] text-slate-500 mt-1.5 flex items-center gap-1">
                <Info size={12} /> Dynamic rejection window before order submit. Can be set between 1s and 30s.
              </p>
            </div>

            <div className="flex flex-col justify-center space-y-2">
              <label className="flex items-center gap-2 cursor-pointer">
                <input
                  type="checkbox"
                  checked={config.autoExecuteOnTimeout}
                  onChange={(e) => setConfig({ ...config, autoExecuteOnTimeout: e.target.checked })}
                  className="rounded bg-slate-950 border-slate-700 text-sky-500 focus:ring-0 w-4 h-4"
                />
                <span className="text-xs font-medium text-slate-200">
                  Auto-Execute on Timeout (Proceed to Order if Not Rejected)
                </span>
              </label>
              <p className="text-[11px] text-slate-400 pl-6">
                If checked, when the countdown expires without rejection, the engine will route the BUY order to the broker.
              </p>
            </div>
          </div>
        </div>

        {/* Section 4B: Strategy Auto-Order Toggles & Daily Max Orders */}
        <div className="bg-slate-900 border border-slate-800 rounded-xl p-5 shadow-sm space-y-4">
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 pb-3 border-b border-slate-800">
            <div>
              <h3 className="text-sm font-bold text-white uppercase tracking-wider">
                Strategy Auto-Order Controls &amp; Daily Limits
              </h3>
              <p className="text-xs text-slate-400 mt-0.5">
                Enable or disable automatic order approvals per strategy and cap daily orders. Telegram alerts always send all valid signals even when auto-orders are OFF or the daily cap is reached.
              </p>
            </div>
            <div className="shrink-0">
              <label className="block text-[10px] font-bold text-sky-400 uppercase mb-1">Intraday Instrument Mode</label>
              <select
                value={config.intradayInstrumentMode || 'Auto'}
                onChange={(e) => setConfig({ ...config, intradayInstrumentMode: e.target.value as 'Auto' | 'Equity' | 'Option' })}
                className="px-3 py-1.5 bg-slate-950 border border-slate-700 rounded-lg text-xs font-semibold text-white focus:outline-none focus:ring-2 focus:ring-sky-500"
              >
                <option value="Auto">Auto-Select Best (Option or Stock)</option>
                <option value="Equity">Equity Only (Stocks)</option>
                <option value="Option">Options Only (ATM CE)</option>
              </select>
            </div>
          </div>
          <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
            {[
              {
                title: '21-EMA Pullback (1–2.5%)',
                enabledKey: 'enableEma21AutoOrders' as const,
                maxKey: 'ema21MaxOrdersPerDay' as const,
                defaultMax: 3,
              },
              {
                title: '5m ORB Breakout (09:15–09:20)',
                enabledKey: 'enableOrb5mAutoOrders' as const,
                maxKey: 'orb5mMaxOrdersPerDay' as const,
                defaultMax: 4,
              },
              {
                title: 'AI Strong Buy',
                enabledKey: 'enableStrongBuyAutoOrders' as const,
                maxKey: 'strongBuyMaxOrdersPerDay' as const,
                defaultMax: 2,
              },
            ].map((item) => (
              <div key={item.enabledKey} className="p-3.5 rounded-xl bg-slate-950 border border-slate-800 space-y-2.5">
                <label className="flex items-center justify-between gap-2 cursor-pointer">
                  <span className="text-xs font-bold text-slate-200">{item.title}</span>
                  <input
                    type="checkbox"
                    checked={Boolean(config[item.enabledKey] ?? true)}
                    onChange={(e) => setConfig({ ...config, [item.enabledKey]: e.target.checked })}
                    className="w-4 h-4 rounded accent-sky-500"
                  />
                </label>
                <div>
                  <label className="block text-[11px] text-slate-400 mb-1">Max Orders / Day</label>
                  <input
                    type="number"
                    min={0}
                    max={50}
                    value={Number(config[item.maxKey] ?? item.defaultMax)}
                    onChange={(e) => setConfig({ ...config, [item.maxKey]: Number(e.target.value) })}
                    className="w-full px-3 py-1.5 bg-slate-900 border border-slate-700 rounded-lg text-xs text-white focus:outline-none focus:ring-2 focus:ring-sky-500"
                  />
                </div>
              </div>
            ))}
          </div>
        </div>

        {/* Section 5: Kill Switch & Circuit Breaker */}
        <div className="bg-slate-900 border border-slate-800 rounded-xl p-5 shadow-sm space-y-4">
          <div className="flex items-center justify-between pb-3 border-b border-slate-800">
            <div className="flex items-center gap-2.5">
              <Power size={20} className={config.killSwitchActive ? 'text-rose-400' : 'text-slate-400'} />
              <div>
                <h3 className="text-sm font-bold text-white uppercase tracking-wider">
                  Account Emergency Kill Switch
                </h3>
                <p className="text-xs text-slate-400 mt-0.5">
                  Instantly halts new orders for this account and prevents strategy execution
                </p>
              </div>
            </div>

            <button
              type="button"
              onClick={() => setConfig({ ...config, killSwitchActive: !config.killSwitchActive })}
              className={`px-4 py-2 rounded-lg text-xs font-bold transition flex items-center gap-1.5 ${
                config.killSwitchActive
                  ? 'bg-rose-600 hover:bg-rose-500 text-white shadow-lg shadow-rose-600/30'
                  : 'bg-slate-800 hover:bg-slate-700 text-slate-300 border border-slate-700'
              }`}
            >
              <Power size={14} />
              {config.killSwitchActive ? 'KILL SWITCH ENGAGED' : 'Disarmed (Normal)'}
            </button>
          </div>
        </div>

        {/* Save & Reset Safe Defaults Actions */}
        <div className="flex flex-wrap items-center justify-between gap-3 pt-2">
          <div className="flex flex-wrap items-center gap-2">
            <button
              type="button"
              onClick={() => handleResetSafeDefaults('intraday')}
              className="px-3.5 py-2 bg-slate-800 hover:bg-slate-700 text-sky-300 border border-slate-700 rounded-lg text-xs font-semibold transition"
            >
              Reset Intraday Defaults
            </button>
            <button
              type="button"
              onClick={() => handleResetSafeDefaults('delivery')}
              className="px-3.5 py-2 bg-slate-800 hover:bg-slate-700 text-emerald-300 border border-slate-700 rounded-lg text-xs font-semibold transition"
            >
              Reset Delivery Defaults
            </button>
            <button
              type="button"
              onClick={() => handleResetSafeDefaults('all')}
              className="px-3.5 py-2 bg-slate-800 hover:bg-slate-700 text-amber-300 border border-slate-700 rounded-lg text-xs font-semibold transition"
            >
              Reset All Safe Defaults
            </button>
          </div>
          <button
            type="submit"
            disabled={isSaving}
            className="flex items-center gap-2 px-8 py-3 bg-gradient-to-r from-sky-500 to-indigo-600 hover:from-sky-400 hover:to-indigo-500 text-white text-sm font-bold rounded-xl shadow-lg shadow-sky-500/25 transition disabled:opacity-50"
          >
            <Save size={18} />
            {isSaving ? 'Saving Configurations...' : 'Save All Intraday & Delivery Rules'}
          </button>
        </div>
      </form>

      {/* Telegram Bot Push Alerts & Commands Card */}
      <div className="bg-slate-900 border border-slate-800 rounded-2xl p-6 space-y-4">
        <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2 border-b border-slate-800 pb-3">
          <div>
            <h3 className="text-base font-bold text-white flex items-center gap-2">
              <Send size={16} className="text-sky-400" />
              Telegram Bot Push Alerts (@Strikesutra_bot)
            </h3>
            <p className="text-xs text-slate-400 mt-0.5">
              Personal DM delivers your 60s BUY/SELL alerts (with 1-tap Reject), order fills, Zerodha reminders &amp; EOD P&amp;L. Signal Group receives market-wide stock ideas only.
            </p>
          </div>
          <div className="flex items-center gap-2 self-start">
            <span className={`px-2.5 py-1 rounded-full border text-[11px] font-semibold ${
              telegramConnected
                ? 'bg-emerald-500/15 text-emerald-300 border-emerald-500/30'
                : 'bg-amber-500/15 text-amber-300 border-amber-500/30'
            }`}>
              {telegramConnected ? `Connected${telegramUsername ? ` (@${telegramUsername})` : ''}` : 'Not Linked'}
            </span>
            <button
              type="button"
              onClick={handleConnectTelegram}
              disabled={isLinkingTelegram}
              className="px-3 py-1 rounded-full bg-sky-500/20 hover:bg-sky-500/30 text-sky-300 border border-sky-500/40 text-[11px] font-bold transition disabled:opacity-50"
            >
              {isLinkingTelegram ? 'Generating...' : telegramConnected ? 'Relink My Telegram' : 'Connect My Telegram'}
            </button>
          </div>
        </div>

        {telegramLinkUrl && (
          <div className="text-xs text-sky-300 bg-sky-500/10 border border-sky-500/20 rounded-lg px-3 py-2">
            If Telegram didn&apos;t open automatically, tap here and press <b>Start</b>:{' '}
            <a href={telegramLinkUrl} target="_blank" rel="noreferrer" className="underline font-semibold">
              {telegramLinkUrl}
            </a>
          </div>
        )}

        <div className="flex flex-col sm:flex-row gap-3">
          <select
            value={telegramTarget}
            onChange={(e) => setTelegramTarget(e.target.value as 'dm' | 'group')}
            className="px-3 py-2.5 bg-slate-950 border border-slate-700 rounded-lg text-xs text-slate-200 focus:outline-none focus:ring-2 focus:ring-sky-500"
          >
            <option value="dm">My Private DM</option>
            <option value="group">Signal Group</option>
          </select>
          <input
            type="text"
            value={telegramMsg}
            onChange={(e) => setTelegramMsg(e.target.value)}
            placeholder="Enter custom message to send via @Strikesutra_bot..."
            className="flex-1 px-3.5 py-2.5 bg-slate-950 border border-slate-700 rounded-lg text-xs text-white focus:outline-none focus:ring-2 focus:ring-sky-500"
          />
          <button
            type="button"
            onClick={handleSendTelegram}
            disabled={isSendingTelegram || !telegramMsg.trim()}
            className="flex items-center justify-center gap-2 px-5 py-2.5 bg-gradient-to-r from-sky-500 to-indigo-600 hover:from-sky-400 hover:to-indigo-500 text-white rounded-lg text-xs font-bold shadow transition disabled:opacity-50"
          >
            <Send size={14} />
            {isSendingTelegram ? 'Sending...' : 'Send Telegram Alert'}
          </button>
        </div>

        {telegramStatus && (
          <p className="text-xs text-emerald-300 font-medium">{telegramStatus}</p>
        )}

        <div className="p-3 rounded-xl bg-slate-950/70 border border-slate-800 text-xs text-slate-400 flex flex-wrap items-center gap-x-5 gap-y-1">
          <span className="font-semibold text-slate-300">Bot Menu Commands (tap <code className="text-sky-300">/</code> in Telegram):</span>
          <span><code className="text-sky-300">/status</code> Broker, funds &amp; NIFTY</span>
          <span><code className="text-sky-300">/pnl</code> Today&apos;s P&amp;L</span>
          <span><code className="text-rose-300">/killswitch</code> Halt trading</span>
          <span><code className="text-sky-300">/help</code> Command list</span>
        </div>
      </div>

      {/* Account Security: Change Password */}
      <form onSubmit={handleChangePassword} className="bg-slate-900 border border-slate-800 rounded-2xl p-6 space-y-4">
        <div className="border-b border-slate-800 pb-3">
          <h3 className="text-base font-bold text-white flex items-center gap-2">
            <ShieldAlert size={16} className="text-amber-400" />
            Account Security — Change Password
          </h3>
          <p className="text-xs text-slate-400 mt-0.5">
            Update your StrikeSutra login password (minimum 8 characters).
          </p>
        </div>
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
          <input
            type="password"
            value={currentPassword}
            onChange={(e) => setCurrentPassword(e.target.value)}
            placeholder="Current Password"
            className="px-3.5 py-2.5 bg-slate-950 border border-slate-700 rounded-lg text-xs text-white focus:outline-none focus:ring-2 focus:ring-sky-500"
          />
          <input
            type="password"
            value={newPassword}
            onChange={(e) => setNewPassword(e.target.value)}
            placeholder="New Password (min 8 chars)"
            className="px-3.5 py-2.5 bg-slate-950 border border-slate-700 rounded-lg text-xs text-white focus:outline-none focus:ring-2 focus:ring-sky-500"
          />
          <input
            type="password"
            value={confirmPassword}
            onChange={(e) => setConfirmPassword(e.target.value)}
            placeholder="Confirm New Password"
            className="px-3.5 py-2.5 bg-slate-950 border border-slate-700 rounded-lg text-xs text-white focus:outline-none focus:ring-2 focus:ring-sky-500"
          />
        </div>
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div>
            {pwdStatus && (
              <p className={`text-xs font-medium ${pwdStatus.ok ? 'text-emerald-300' : 'text-rose-400'}`}>
                {pwdStatus.msg}
              </p>
            )}
          </div>
          <button
            type="submit"
            disabled={isChangingPwd}
            className="px-5 py-2 bg-slate-800 hover:bg-slate-700 text-white border border-slate-700 rounded-lg text-xs font-bold transition disabled:opacity-50"
          >
            {isChangingPwd ? 'Updating...' : 'Update Password'}
          </button>
        </div>
      </form>

      {/* Confirmation Modal for Switching Trading Mode */}
      {showModeModal && selectedAccount && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/75 backdrop-blur-sm">
          <div className="bg-slate-900 border border-slate-800 rounded-2xl max-w-md w-full p-6 shadow-2xl space-y-4">
            <div className="flex items-center justify-between pb-3 border-b border-slate-800">
              <div className="flex items-center gap-2.5 text-amber-400">
                <AlertTriangle size={22} />
                <h3 className="font-bold text-white text-base">
                  Confirm Trading Mode Switch
                </h3>
              </div>
              <button
                type="button"
                onClick={() => setShowModeModal(false)}
                className="text-slate-400 hover:text-white"
              >
                <XCircle size={20} />
              </button>
            </div>

            <div className="space-y-3 text-xs text-slate-300 leading-relaxed">
              <p>
                You are about to switch account <span className="font-bold text-white">{selectedAccount.accountName}</span> from{' '}
                <span className="font-bold text-sky-400">{selectedAccount.tradingMode} Trading</span> to{' '}
                <span className={`font-bold ${selectedAccount.tradingMode === 'Live' ? 'text-emerald-400' : 'text-rose-400'}`}>
                  {selectedAccount.tradingMode === 'Live' ? 'Paper Trading' : 'Live Trading'}
                </span>.
              </p>

              {selectedAccount.tradingMode === 'Paper' && (
                <div className="p-3 rounded-lg bg-rose-500/10 border border-rose-500/30 text-rose-300 space-y-1">
                  <div className="font-bold flex items-center gap-1.5">
                    <ShieldAlert size={14} /> LIVE TRADING WARNING:
                  </div>
                  <div>
                    Real capital will be at stake. When signals trigger and are approved, real orders will be placed at your broker. Auto-execute on timeout will be turned off for extra safety.
                  </div>
                </div>
              )}

              {selectedAccount.tradingMode === 'Live' && (
                <div className="p-3 rounded-lg bg-emerald-500/10 border border-emerald-500/30 text-emerald-300">
                  Switching to Paper Trading will simulate all executions safely without routing to the broker or risking actual funds.
                </div>
              )}
            </div>

            <div className="flex items-center justify-end gap-3 pt-3 border-t border-slate-800">
              <button
                type="button"
                onClick={() => setShowModeModal(false)}
                className="px-4 py-2 rounded-lg bg-slate-800 text-slate-300 hover:bg-slate-700 text-xs font-semibold"
              >
                Cancel
              </button>
              <button
                type="button"
                disabled={isTogglingMode}
                onClick={handleToggleTradingMode}
                className={`px-4 py-2 rounded-lg text-xs font-bold text-white transition ${
                  selectedAccount.tradingMode === 'Live'
                    ? 'bg-emerald-600 hover:bg-emerald-500'
                    : 'bg-rose-600 hover:bg-rose-500'
                }`}
              >
                {isTogglingMode ? 'Switching...' : `Confirm Switch to ${selectedAccount.tradingMode === 'Live' ? 'Paper' : 'Live'}`}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
};
