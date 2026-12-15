export default async function handler(req, res) {
  res.setHeader('Access-Control-Allow-Origin', '*');
  res.setHeader('Access-Control-Allow-Methods', 'GET, OPTIONS');
  res.setHeader('Cache-Control', 'no-store, max-age=0');

  if (req.method === 'OPTIONS') {
    return res.status(200).end();
  }

  const projectId = 'passionstar-2014d';
  const collectionName = 'tino_personal_tasks';
  const url = `https://firestore.googleapis.com/v1/projects/${projectId}/databases/(default)/documents/${collectionName}?pageSize=200`;

  const decodeValue = (v) => {
    if (!v || typeof v !== 'object') return null;
    if ('stringValue' in v) return v.stringValue;
    if ('booleanValue' in v) return v.booleanValue;
    if ('integerValue' in v) return Number(v.integerValue);
    if ('doubleValue' in v) return Number(v.doubleValue);
    if ('nullValue' in v) return null;
    if ('arrayValue' in v) return (v.arrayValue.values || []).map(decodeValue);
    if ('mapValue' in v) {
      const obj = {};
      for (const [k, val] of Object.entries(v.mapValue.fields || {})) {
        obj[k] = decodeValue(val);
      }
      return obj;
    }
    return null;
  };

  const todayVn = () => {
    const now = new Date(Date.now() + 7 * 3600000);
    return now.toISOString().slice(0, 10);
  };

  const daysUntil = (ymd, todayStr) => {
    if (!ymd || !/^\d{4}-\d{2}-\d{2}$/.test(ymd)) return null;
    const a = Date.UTC(Number(todayStr.slice(0, 4)), Number(todayStr.slice(5, 7)) - 1, Number(todayStr.slice(8, 10)));
    const b = Date.UTC(Number(ymd.slice(0, 4)), Number(ymd.slice(5, 7)) - 1, Number(ymd.slice(8, 10)));
    return Math.round((b - a) / 86400000);
  };

  try {
    const resp = await fetch(url);
    if (!resp.ok) {
      return res.status(502).json({ ok: false, error: `Firestore REST error ${resp.status}` });
    }
    const json = await resp.json();
    const docs = Array.isArray(json.documents) ? json.documents : [];
    const today = todayVn();

    const tasks = docs
      .map((d) => {
        const obj = {};
        for (const [k, v] of Object.entries(d.fields || {})) {
          obj[k] = decodeValue(v);
        }
        obj.id = obj.id || d.name.split('/').pop();
        return obj;
      })
      .filter((t) => !t.archived && t.status !== 'done');

    const enriched = tasks.map((t) => {
      const dl = t.deadlineDate || t.dueDate || '';
      const dlTime = t.deadlineTime || t.dueTime || '';
      const diff = daysUntil(dl, today);
      return {
        id: t.id,
        title: t.title || '',
        space: t.space || 'company',
        status: t.status === 'blocked' || t.status === 'waiting' ? 'blocked' : 'pending',
        priority: t.priority || 'medium',
        duration: t.duration || '15m',
        department: t.department || '',
        blockedDept: t.blockedDept || '',
        assignedBy: t.assignedBy || '',
        deadlineDate: dl,
        deadlineTime: dlTime,
        daysLeft: diff
      };
    });

    const overdueCount = enriched.filter((t) => t.daysLeft !== null && t.daysLeft < 0).length;
    const todayCount = enriched.filter((t) => t.daysLeft === 0).length;
    const soonCount = enriched.filter((t) => t.daysLeft !== null && t.daysLeft > 0 && t.daysLeft <= 2).length;
    const blockedCount = enriched.filter((t) => t.status === 'blocked').length;
    const quick5Count = enriched.filter((t) => t.duration === '5m').length;

    const sorted = [...enriched].sort((a, b) => {
      const da = a.daysLeft === null ? 999 : a.daysLeft;
      const db = b.daysLeft === null ? 999 : b.daysLeft;
      if (da !== db) return da - db;
      if (a.status === 'blocked' && b.status !== 'blocked') return -1;
      if (b.status === 'blocked' && a.status !== 'blocked') return 1;
      return 0;
    });

    return res.status(200).json({
      ok: true,
      updatedAt: new Date().toISOString(),
      today,
      appUrl: 'https://passion-star-webapp.vercel.app/task/',
      summary: {
        totalOpen: enriched.length,
        overdue: overdueCount,
        dueToday: todayCount,
        dueSoon: soonCount,
        blocked: blockedCount,
        quick5: quick5Count
      },
      topTasks: sorted.slice(0, 6)
    });
  } catch (err) {
    return res.status(500).json({ ok: false, error: err?.message || 'Widget fetch failed' });
  }
}
