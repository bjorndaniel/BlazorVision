(function (global) {
    "use strict";

    const createImageLifecycle = function (environment) {
        const operations = new Map();
        const timeoutMilliseconds = 30000;

        const failed = function (selectionId) {
            return {
                selectionId: selectionId,
                succeeded: false,
                dataUrl: null
            };
        };

        const complete = function (operation, result) {
            if (operation.settled) {
                return false;
            }

            operation.settled = true;
            if (operations.get(operation.componentId) === operation) {
                operations.delete(operation.componentId);
            }

            if (operation.timeoutId !== null) {
                environment.clearTimeout(operation.timeoutId);
                operation.timeoutId = null;
            }

            const reader = operation.reader;
            if (reader !== null) {
                reader.onload = null;
                reader.onerror = null;
                reader.onabort = null;
            }

            const probe = operation.probe;
            if (probe !== null) {
                probe.onload = null;
                probe.onerror = null;
                try {
                    probe.src = "";
                } catch {
                    // Some image implementations may reject assignment while being torn down.
                }
            }

            const resolve = operation.resolve;
            operation.resolve = null;
            operation.reader = null;
            operation.probe = null;
            operation.dataUrl = null;

            if (reader !== null && reader.readyState === 1) {
                try {
                    reader.abort();
                } catch {
                    // Cleanup is already complete even if an implementation rejects abort.
                }
            }

            if (resolve !== null) {
                resolve(result);
            }

            return true;
        };

        const cancelImageRead = function (componentId, selectionId) {
            const operation = operations.get(componentId);
            if (operation === undefined ||
                (selectionId !== undefined && selectionId !== null &&
                    operation.selectionId !== selectionId)) {
                return false;
            }

            return complete(operation, failed(operation.selectionId));
        };

        const readImage = function (input, componentId, selectionId) {
            // Every selection supersedes prior work for this component, even when the new
            // selection is invalid and no FileReader will be created.
            cancelImageRead(componentId);

            const file = input && input.files ? input.files[0] : null;
            if (!file || file.size === 0 ||
                typeof file.type !== "string" ||
                !file.type.toLowerCase().startsWith("image/")) {
                return Promise.resolve(failed(selectionId));
            }

            return new Promise(function (resolve) {
                let reader;
                try {
                    reader = new environment.FileReader();
                } catch {
                    resolve(failed(selectionId));
                    return;
                }

                const operation = {
                    componentId: componentId,
                    selectionId: selectionId,
                    reader: reader,
                    probe: null,
                    timeoutId: null,
                    dataUrl: null,
                    resolve: resolve,
                    settled: false
                };
                operations.set(componentId, operation);

                operation.timeoutId = environment.setTimeout(function () {
                    complete(operation, failed(selectionId));
                }, timeoutMilliseconds);

                reader.onerror = function () {
                    complete(operation, failed(selectionId));
                };
                reader.onabort = function () {
                    complete(operation, failed(selectionId));
                };
                reader.onload = function () {
                    if (operations.get(componentId) !== operation ||
                        typeof reader.result !== "string") {
                        complete(operation, failed(selectionId));
                        return;
                    }

                    operation.dataUrl = reader.result;
                    let probe;
                    try {
                        probe = new environment.Image();
                    } catch {
                        complete(operation, failed(selectionId));
                        return;
                    }

                    operation.probe = probe;
                    probe.onerror = function () {
                        complete(operation, failed(selectionId));
                    };
                    probe.onload = function () {
                        if (operations.get(componentId) !== operation) {
                            complete(operation, failed(selectionId));
                            return;
                        }

                        complete(operation, {
                            selectionId: selectionId,
                            succeeded: true,
                            dataUrl: operation.dataUrl
                        });
                    };
                    try {
                        probe.src = operation.dataUrl;
                    } catch {
                        complete(operation, failed(selectionId));
                    }
                };

                try {
                    reader.readAsDataURL(file);
                } catch {
                    complete(operation, failed(selectionId));
                }
            });
        };

        return {
            readImage: readImage,
            cancelImageRead: cancelImageRead
        };
    };

    if (typeof module === "object" && module !== null && module.exports) {
        module.exports = { createImageLifecycle: createImageLifecycle };
    }

    if (global !== null && global.window === global) {
        const lifecycle = createImageLifecycle(global);
        global.blazorVision = global.blazorVision || {};
        global.blazorVision.readImage = lifecycle.readImage;
        global.blazorVision.cancelImageRead = lifecycle.cancelImageRead;
    }
})(typeof globalThis === "undefined" ? null : globalThis);
