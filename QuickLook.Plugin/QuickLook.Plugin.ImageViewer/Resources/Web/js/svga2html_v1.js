/**
 * SvgaV1Viewer: SVGA 1.x animation preview (ZIP/JSON, svgaplayerweb).
 */
class SvgaV1Viewer {
    async play() {
        try {
            const path = await chrome.webview.hostObjects.external.GetPath();
            const size = JSON.parse(await chrome.webview.hostObjects.external.GetSize());
            const parser = new SVGA.Parser('#canvas');
            const player = new SVGA.Player('#canvas');
            const canvas = document.getElementById('canvas');

            canvas.width = size.width;
            canvas.height = size.height;

            parser.load('https://' + path, function (videoItem) {
                if (!videoItem) {
                    SvgaV1Viewer.markFailed();
                    return;
                }

                player.setVideoItem(videoItem);
                player.startAnimation();
                SvgaV1Viewer.markReady();
            });
        } catch (error) {
            SvgaV1Viewer.markFailed();
        }
    }

    static markReady() {
        const canvas = document.getElementById('canvas');
        if (canvas)
            canvas.dataset.quicklookReady = '1';
        window.__quicklookPostReady?.();
    }

    static markFailed() {
        if (!document.getElementById('__quicklook_svga_error')) {
            const message = document.createElement('div');
            message.id = '__quicklook_svga_error';
            message.textContent = 'This animation could not be rendered.';
            message.style.cssText =
                'position:fixed;inset:0;display:flex;align-items:center;justify-content:center;' +
                'padding:32px;font:14px/1.6 "Segoe UI",sans-serif;color:#888;text-align:center;';
            document.body.appendChild(message);
        }

        window.__quicklookPostReady?.();
    }
}

new SvgaV1Viewer().play().catch(() => SvgaV1Viewer.markFailed());
