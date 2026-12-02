import crypto from 'crypto';

const DEFAULT_PROJECT_ID = 'passionstar-2014d';

const SPARK_LIMITS = {
    readsDaily: 50000,
    writesDaily: 20000,
    deletesDaily: 20000,
    storageBytes: 1073741824, // 1 GiB
    maxDocBytes: 1048576      // 1 MiB / document
};

function base64UrlEncode(input) {
    const buf = Buffer.isBuffer(input) ? input : Buffer.from(String(input), 'utf8');
    return buf.toString('base64').replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
}

export function getPacificQuotaWindow(now = new Date()) {
    const fmt = new Intl.DateTimeFormat('en-US', {
        timeZone: 'America/Los_Angeles',
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
        hour: '2-digit',
        minute: '2-digit',
        second: '2-digit',
        hour12: false
    });
    const parts = Object.fromEntries(fmt.formatToParts(now).map(p => [p.type, p.value]));
    const hour = Number(parts.hour) % 24;
    const minute = Number(parts.minute);
    const second = Number(parts.second);
    const elapsedMs = ((hour * 3600) + (minute * 60) + second) * 1000 + now.getMilliseconds();
    const startMs = now.getTime() - elapsedMs;
    const endMs = Math.max(now.getTime(), startMs + 60000);
    const resetMs = startMs + 86400000;

    return {
        dayKey: `${parts.year}-${parts.month}-${parts.day}`,
        startIso: new Date(startMs).toISOString(),
        endIso: new Date(endMs).toISOString(),
        resetAtIso: new Date(resetMs).toISOString(),
        elapsedHours: Math.max(0.05, elapsedMs / 3600000)
    };
}

export function parseServiceAccountInput(rawInput) {
    if (!rawInput) return null;
    let parsed = rawInput;
    if (typeof rawInput === 'string') {
        const trimmed = rawInput.trim();
        if (!trimmed) return null;
        parsed = JSON.parse(trimmed);
    }
    if (!parsed || typeof parsed !== 'object') return null;
    const clientEmail = String(parsed.client_email || '').trim();
    const privateKey = String(parsed.private_key || '').replace(/\\n/g, '\n').trim();
    const projectId = String(parsed.project_id || DEFAULT_PROJECT_ID).trim();
    if (!clientEmail || !privateKey.includes('PRIVATE KEY')) {
        throw new Error('Service Account JSON thiếu client_email hoặc private_key hợp lệ.');
    }
    return { clientEmail, privateKey, projectId };
}

async function getGoogleAccessToken(sa) {
    const nowSec = Math.floor(Date.now() / 1000);
    const header = { alg: 'RS256', typ: 'JWT' };
    const claimSet = {
        iss: sa.clientEmail,
        scope: 'https://www.googleapis.com/auth/monitoring.read',
        aud: 'https://oauth2.googleapis.com/token',
        iat: nowSec - 30,
        exp: nowSec + 3300
    };
    const unsignedJwt = `${base64UrlEncode(JSON.stringify(header))}.${base64UrlEncode(JSON.stringify(claimSet))}`;
    const signer = crypto.createSign('RSA-SHA256');
    signer.update(unsignedJwt);
    signer.end();
    const signature = signer.sign(sa.privateKey);
    const assertion = `${unsignedJwt}.${base64UrlEncode(signature)}`;

    const tokenResp = await fetch('https://oauth2.googleapis.com/token', {
        method: 'POST',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
        body: new URLSearchParams({
            grant_type: 'urn:ietf:params:oauth:grant-type:jwt-bearer',
            assertion
        }).toString()
    });

    const tokenJson = await tokenResp.json();
    if (!tokenResp.ok || !tokenJson.access_token) {
        throw new Error(tokenJson.error_description || tokenJson.error || 'Không thể lấy OAuth2 token từ Google.');
    }
    return tokenJson.access_token;
}

async function sumMonitoringMetric(accessToken, projectId, metricType, startIso, endIso) {
    let total = 0;
    let pageToken = '';

    do {
        const params = new URLSearchParams({
            filter: `metric.type="${metricType}"`,
            'interval.startTime': startIso,
            'interval.endTime': endIso,
            'aggregation.alignmentPeriod': '3600s',
            'aggregation.perSeriesAligner': 'ALIGN_SUM',
            'aggregation.crossSeriesReducer': 'REDUCE_SUM'
        });
        if (pageToken) params.set('pageToken', pageToken);

        const url = `https://monitoring.googleapis.com/v3/projects/${encodeURIComponent(projectId)}/timeSeries?${params.toString()}`;
        const resp = await fetch(url, {
            method: 'GET',
            headers: { Authorization: `Bearer ${accessToken}` }
        });
        const data = await resp.json();

        if (!resp.ok) {
            const errMsg = data?.error?.message || `Cloud Monitoring HTTP ${resp.status}`;
            throw new Error(errMsg);
        }

        const seriesList = Array.isArray(data.timeSeries) ? data.timeSeries : [];
        for (const series of seriesList) {
            const points = Array.isArray(series.points) ? series.points : [];
            for (const pt of points) {
                const v = pt?.value;
                if (!v) continue;
                if (v.int64Value !== undefined) total += Number(v.int64Value) || 0;
                else if (v.doubleValue !== undefined) total += Math.round(Number(v.doubleValue) || 0);
            }
        }
        pageToken = data.nextPageToken || '';
    } while (pageToken);

    return total;
}

export async function queryFirebaseCloudMonitoring(rawCredentials, requestedProjectId = DEFAULT_PROJECT_ID) {
    const envRaw = process.env.FIREBASE_SERVICE_ACCOUNT_JSON || '';
    const sa = parseServiceAccountInput(rawCredentials || envRaw);
    if (!sa) {
        return {
            status: 'unconfigured',
            hasEnvCredentials: Boolean(envRaw.trim()),
            projectId: requestedProjectId || DEFAULT_PROJECT_ID,
            limits: SPARK_LIMITS,
            window: getPacificQuotaWindow()
        };
    }

    const projectId = requestedProjectId || sa.projectId || DEFAULT_PROJECT_ID;
    const windowInfo = getPacificQuotaWindow();
    const accessToken = await getGoogleAccessToken(sa);

    const [readsToday, writesToday, deletesToday] = await Promise.all([
        sumMonitoringMetric(accessToken, projectId, 'firestore.googleapis.com/document/read_ops_count', windowInfo.startIso, windowInfo.endIso),
        sumMonitoringMetric(accessToken, projectId, 'firestore.googleapis.com/document/write_ops_count', windowInfo.startIso, windowInfo.endIso),
        sumMonitoringMetric(accessToken, projectId, 'firestore.googleapis.com/document/delete_ops_count', windowInfo.startIso, windowInfo.endIso)
    ]);

    return {
        status: 'success',
        source: rawCredentials ? 'client_service_account' : 'server_env',
        hasEnvCredentials: Boolean(envRaw.trim()),
        projectId,
        serviceAccountEmail: sa.clientEmail,
        window: windowInfo,
        limits: SPARK_LIMITS,
        metrics: {
            readsToday,
            readsRemaining: Math.max(0, SPARK_LIMITS.readsDaily - readsToday),
            writesToday,
            writesRemaining: Math.max(0, SPARK_LIMITS.writesDaily - writesToday),
            deletesToday,
            deletesRemaining: Math.max(0, SPARK_LIMITS.deletesDaily - deletesToday)
        },
        fetchedAt: new Date().toISOString()
    };
}

export default async function handler(req, res) {
    res.setHeader('Cache-Control', 'no-store, max-age=0');

    if (req.method === 'OPTIONS') {
        return res.status(200).end();
    }

    try {
        let body = {};
        if (req.method === 'POST') {
            if (typeof req.body === 'string' && req.body.trim()) {
                body = JSON.parse(req.body);
            } else if (req.body && typeof req.body === 'object') {
                body = req.body;
            }
        }

        const mode = (req.query && req.query.mode) || body.mode || '';
        if (mode === 'status' && !body.serviceAccount) {
            const hasEnv = Boolean((process.env.FIREBASE_SERVICE_ACCOUNT_JSON || '').trim());
            if (!hasEnv) {
                return res.status(200).json({
                    status: 'unconfigured',
                    hasEnvCredentials: false,
                    projectId: DEFAULT_PROJECT_ID,
                    limits: SPARK_LIMITS,
                    window: getPacificQuotaWindow()
                });
            }
        }

        const result = await queryFirebaseCloudMonitoring(
            body.serviceAccount || null,
            body.projectId || DEFAULT_PROJECT_ID
        );
        return res.status(200).json(result);
    } catch (error) {
        return res.status(200).json({
            status: 'error',
            message: error.message || 'Lỗi truy vấn Cloud Monitoring API',
            limits: SPARK_LIMITS,
            window: getPacificQuotaWindow()
        });
    }
}
