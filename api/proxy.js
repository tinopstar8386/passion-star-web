export default async function handler(req, res) {
    const targetUrl = 'https://script.google.com/macros/s/AKfycbyTs0IMHFSOi9NH-UPPCq85oieHpM7w_dKE1WdJxj01vDB4ycdwPvo9udh8Df-Ashg_Fg/exec';

    const fetchWithTimeout = async (url, options = {}, timeoutMs = 18000) => {
        const controller = new AbortController();
        const timer = setTimeout(() => controller.abort(), timeoutMs);
        try {
            return await fetch(url, { ...options, signal: controller.signal });
        } finally {
            clearTimeout(timer);
        }
    };

    try {
        let requestBody = req.body;
        if (typeof requestBody === 'object' && requestBody !== null) {
            requestBody = JSON.stringify(requestBody);
        } else if (typeof requestBody !== 'string' || !requestBody.trim()) {
            requestBody = '{}';
        }
        try {
            const doubleParsed = JSON.parse(requestBody);
            if (typeof doubleParsed === 'string') requestBody = doubleParsed;
        } catch (_) {}

        const parseGasResponse = (text) => {
            try {
                const parsed = JSON.parse(text);
                if (parsed && typeof parsed === 'object') return parsed;
            } catch (_) {}
            return {
                status: 'error',
                proxyNetworkError: true,
                message: 'Lỗi từ Google: ' + String(text || '').replace(/<[^>]+>/g, ' ').trim().substring(0, 120)
            };
        };

        // Ưu tiên GET ?req=... vì doGet của GAS Web App xử lý đầy đủ toàn bộ action (lấy OTP mail, forward, thiết bị)
        const encodedReq = encodeURIComponent(requestBody);
        if (encodedReq.length <= 3500) {
            try {
                const getResp = await fetchWithTimeout(`${targetUrl}?req=${encodedReq}`, {
                    method: 'GET',
                    redirect: 'follow'
                }, 18000);
                const getData = parseGasResponse(await getResp.text());
                if (getData && !getData.proxyNetworkError && (getData.status === 'success' || getData.status === 'error')) {
                    return res.status(200).json(getData);
                }
            } catch (_) {
                // Thử dự phòng bằng POST bên dưới
            }
        }

        // Dự phòng POST nếu payload quá lớn hoặc GET không trả về status/data hợp lệ
        const postResp = await fetchWithTimeout(targetUrl, {
            method: 'POST',
            body: requestBody,
            headers: { 'Content-Type': 'text/plain;charset=utf-8' },
            redirect: 'follow'
        }, 18000);
        const postData = parseGasResponse(await postResp.text());
        if (postData && postData.proxyNetworkError) {
            return res.status(502).json(postData);
        }
        return res.status(200).json(postData);
    } catch (error) {
        const msg = error && error.name === 'AbortError'
            ? 'Hết thời gian kết nối tới Google Apps Script (timeout)'
            : (error && error.message) || 'Lỗi proxy không xác định';
        return res.status(502).json({ status: 'error', proxyNetworkError: true, message: msg });
    }
}
