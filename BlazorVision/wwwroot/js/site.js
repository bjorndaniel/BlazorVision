(function (global) {
    "use strict";

    // Custom Vision accepts ordinary raster images; these limits also bound browser-side
    // FileReader/base64 work and decoded-image resource use for this demonstration app.
    const maximumImageBytes = 4 * 1024 * 1024;
    const maximumBase64Characters = Math.ceil(maximumImageBytes / 3) * 4;
    const maximumImageWidth = 8192;
    const maximumImageHeight = 8192;
    const maximumImagePixels = 40 * 1000 * 1000;
    const acceptedImageTypes = Object.freeze([
        "image/jpeg",
        "image/png",
        "image/gif",
        "image/bmp"
    ]);
    const acceptedImageTypeSet = new Set(acceptedImageTypes);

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
            const mediaType = file && typeof file.type === "string"
                ? file.type.toLowerCase()
                : "";
            if (!file || !Number.isFinite(file.size) || file.size <= 0 ||
                file.size > maximumImageBytes ||
                !acceptedImageTypeSet.has(mediaType)) {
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

                    const expectedPrefix = "data:" + mediaType + ";base64,";
                    if (reader.result.length > expectedPrefix.length + maximumBase64Characters ||
                        reader.result.slice(0, expectedPrefix.length).toLowerCase() !== expectedPrefix) {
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

                        const width = probe.naturalWidth;
                        const height = probe.naturalHeight;
                        if (!Number.isSafeInteger(width) || !Number.isSafeInteger(height) ||
                            width <= 0 || height <= 0 ||
                            width > maximumImageWidth || height > maximumImageHeight ||
                            width * height > maximumImagePixels) {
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
        module.exports = {
            createImageLifecycle: createImageLifecycle,
            imageLimits: Object.freeze({
                maximumImageBytes: maximumImageBytes,
                maximumImageWidth: maximumImageWidth,
                maximumImageHeight: maximumImageHeight,
                maximumImagePixels: maximumImagePixels,
                acceptedImageTypes: acceptedImageTypes
            })
        };
    }

    if (global !== null && global.window === global) {
        const lifecycle = createImageLifecycle(global);
        global.blazorVision = global.blazorVision || {};
        global.blazorVision.readImage = lifecycle.readImage;
        global.blazorVision.cancelImageRead = lifecycle.cancelImageRead;
    }
})(typeof globalThis === "undefined" ? null : globalThis);
