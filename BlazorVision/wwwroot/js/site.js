window.blazorVision = window.blazorVision || {};

(() => {
    "use strict";

    let activeOperation = null;

    function failed(selectionId) {
        return {
            selectionId: selectionId,
            succeeded: false,
            dataUrl: null
        };
    }

    window.blazorVision.readImage = function (input, selectionId) {
        if (activeOperation !== null) {
            activeOperation.cancelled = true;
            if (activeOperation.reader !== null &&
                activeOperation.reader.readyState === FileReader.LOADING) {
                activeOperation.reader.abort();
            }
        }

        const file = input && input.files ? input.files[0] : null;
        if (!file || file.size === 0 ||
            typeof file.type !== "string" ||
            !file.type.toLowerCase().startsWith("image/")) {
            return Promise.resolve(failed(selectionId));
        }

        return new Promise((resolve) => {
            const operation = {
                selectionId: selectionId,
                reader: new FileReader(),
                cancelled: false,
                settled: false,
                probe: null,
                timeout: null
            };
            activeOperation = operation;

            const finish = (result) => {
                if (operation.settled) {
                    return;
                }

                operation.settled = true;
                operation.reader.onload = null;
                operation.reader.onerror = null;
                operation.reader.onabort = null;
                if (operation.timeout !== null) {
                    clearTimeout(operation.timeout);
                }
                if (operation.probe !== null) {
                    operation.probe.onload = null;
                    operation.probe.onerror = null;
                    operation.probe.src = "";
                }
                if (activeOperation === operation) {
                    activeOperation = null;
                }
                resolve(result);
            };

            operation.timeout = setTimeout(() => {
                operation.cancelled = true;
                if (operation.reader.readyState === FileReader.LOADING) {
                    operation.reader.abort();
                }
                finish(failed(selectionId));
            }, 30000);

            operation.reader.onerror = () => finish(failed(selectionId));
            operation.reader.onabort = () => finish(failed(selectionId));
            operation.reader.onload = () => {
                if (operation.cancelled || activeOperation !== operation ||
                    typeof operation.reader.result !== "string") {
                    finish(failed(selectionId));
                    return;
                }

                const dataUrl = operation.reader.result;
                const probe = new Image();
                operation.probe = probe;
                probe.onerror = () => finish(failed(selectionId));
                probe.onload = () => {
                    if (operation.cancelled || activeOperation !== operation) {
                        finish(failed(selectionId));
                        return;
                    }

                    finish({
                        selectionId: selectionId,
                        succeeded: true,
                        dataUrl: dataUrl
                    });
                };
                probe.src = dataUrl;
            };

            try {
                operation.reader.readAsDataURL(file);
            } catch {
                finish(failed(selectionId));
            }
        });
    };
})();
