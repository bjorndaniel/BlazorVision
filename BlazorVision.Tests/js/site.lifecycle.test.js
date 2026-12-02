"use strict";

const assert = require("node:assert/strict");
const path = require("node:path");
const { createImageLifecycle, imageLimits } = require(path.join(
    __dirname,
    "../../BlazorVision/wwwroot/js/site.js"));

function createEnvironment() {
    let nextTimerId = 1;
    const timers = new Map();

    class FakeFileReader {
        constructor() {
            this.readyState = 0;
            this.result = null;
            this.onload = null;
            this.onerror = null;
            this.onabort = null;
            this.abortCount = 0;
            this.hadAbortHandlerWhenAborted = null;
            FakeFileReader.instances.push(this);
        }

        readAsDataURL(file) {
            this.file = file;
            this.readyState = 1;
        }

        succeed(dataUrl) {
            this.result = dataUrl;
            this.readyState = 2;
            const handler = this.onload;
            if (handler !== null) {
                handler();
            }
        }

        abort() {
            this.abortCount++;
            this.hadAbortHandlerWhenAborted = this.onabort !== null;
            this.readyState = 2;
            const handler = this.onabort;
            if (handler !== null) {
                handler();
            }
        }
    }
    FakeFileReader.instances = [];

    class FakeImage {
        constructor() {
            this.onload = null;
            this.onerror = null;
            this.naturalWidth = 1;
            this.naturalHeight = 1;
            this.assignedSources = [];
            this._src = "";
            FakeImage.instances.push(this);
        }

        set src(value) {
            this._src = value;
            this.assignedSources.push(value);
        }

        get src() {
            return this._src;
        }
    }
    FakeImage.instances = [];

    return {
        FileReader: FakeFileReader,
        Image: FakeImage,
        setTimeout(callback, milliseconds) {
            const id = nextTimerId++;
            timers.set(id, {
                callback,
                milliseconds,
                clearCount: 0
            });
            return id;
        },
        clearTimeout(id) {
            const timer = timers.get(id);
            if (timer !== undefined) {
                timer.clearCount++;
            }
        },
        timers,
        readers: FakeFileReader.instances,
        images: FakeImage.instances,
        fireTimer(id) {
            const timer = timers.get(id);
            assert.ok(timer, `timer ${id} should exist`);
            timer.callback();
        }
    };
}

const validInput = {
    files: [{ size: 10, type: "image/png" }]
};

async function pendingProbeIsImmediatelyCleanedWhenSuperseded() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const oldPromise = lifecycle.readImage(validInput, "component", 1);
    const oldReader = environment.readers[0];
    const oldTimer = environment.timers.get(1);

    oldReader.succeed("data:image/png;base64,AQ==");
    const oldProbe = environment.images[0];
    assert.equal(typeof oldProbe.onload, "function");
    assert.equal(typeof oldProbe.onerror, "function");

    const newPromise = lifecycle.readImage(validInput, "component", 2);

    assert.equal(oldProbe.onload, null);
    assert.equal(oldProbe.onerror, null);
    assert.equal(oldProbe.src, "");
    assert.equal(oldTimer.clearCount, 1);
    assert.deepEqual(await oldPromise, {
        selectionId: 1,
        succeeded: false,
        dataUrl: null
    });

    assert.equal(lifecycle.cancelImageRead("component", 2), true);
    assert.equal(environment.readers[1].abortCount, 1);
    assert.deepEqual(await newPromise, {
        selectionId: 2,
        succeeded: false,
        dataUrl: null
    });
}

async function invalidSelectionStillSupersedesLoadingReader() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const oldPromise = lifecycle.readImage(validInput, "component", 10);
    const oldReader = environment.readers[0];

    const invalidResult = await lifecycle.readImage({ files: [] }, "component", 11);

    assert.equal(oldReader.abortCount, 1);
    assert.equal(oldReader.onload, null);
    assert.equal(oldReader.onerror, null);
    assert.equal(oldReader.onabort, null);
    assert.equal(oldReader.hadAbortHandlerWhenAborted, false);
    assert.equal(environment.timers.get(1).clearCount, 1);
    assert.equal(environment.readers.length, 1);
    assert.deepEqual(await oldPromise, {
        selectionId: 10,
        succeeded: false,
        dataUrl: null
    });
    assert.deepEqual(invalidResult, {
        selectionId: 11,
        succeeded: false,
        dataUrl: null
    });
}

async function timeoutCleanupOrdersAbortAndIsIdempotent() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const promise = lifecycle.readImage(validInput, "component", 20);
    const reader = environment.readers[0];

    environment.fireTimer(1);
    environment.fireTimer(1);

    assert.equal(reader.abortCount, 1);
    assert.equal(reader.hadAbortHandlerWhenAborted, false);
    assert.equal(environment.timers.get(1).clearCount, 1);
    assert.equal(lifecycle.cancelImageRead("component", 20), false);
    assert.deepEqual(await promise, {
        selectionId: 20,
        succeeded: false,
        dataUrl: null
    });
}

async function explicitDisposalCancellationCleansOutstandingOperation() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const promise = lifecycle.readImage(validInput, "component", 30);
    const reader = environment.readers[0];

    assert.equal(lifecycle.cancelImageRead("component", 30), true);
    assert.equal(lifecycle.cancelImageRead("component", 30), false);

    assert.equal(reader.abortCount, 1);
    assert.equal(reader.onload, null);
    assert.equal(reader.onerror, null);
    assert.equal(reader.onabort, null);
    assert.equal(environment.timers.get(1).clearCount, 1);
    assert.deepEqual(await promise, {
        selectionId: 30,
        succeeded: false,
        dataUrl: null
    });
}

async function separateOwnersDoNotCancelEachOthersWork() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const firstOwnerOldPromise = lifecycle.readImage(validInput, "first-owner", 40);
    const secondOwnerPromise = lifecycle.readImage(validInput, "second-owner", 50);
    const firstOwnerOldReader = environment.readers[0];
    const secondOwnerReader = environment.readers[1];

    const firstOwnerNewPromise = lifecycle.readImage(validInput, "first-owner", 41);

    assert.equal(firstOwnerOldReader.abortCount, 1);
    assert.equal(secondOwnerReader.abortCount, 0);
    assert.equal(typeof secondOwnerReader.onload, "function");
    assert.equal(environment.timers.get(2).clearCount, 0);

    secondOwnerReader.succeed("data:image/png;base64,Ag==");
    environment.images[0].onload();
    assert.deepEqual(await secondOwnerPromise, {
        selectionId: 50,
        succeeded: true,
        dataUrl: "data:image/png;base64,Ag=="
    });

    assert.equal(lifecycle.cancelImageRead("first-owner", 41), true);
    assert.deepEqual(await firstOwnerOldPromise, {
        selectionId: 40,
        succeeded: false,
        dataUrl: null
    });
    assert.deepEqual(await firstOwnerNewPromise, {
        selectionId: 41,
        succeeded: false,
        dataUrl: null
    });
}

async function capturedLateCallbackCannotCompleteSupersedingOperation() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const oldPromise = lifecycle.readImage(validInput, "component", 60);
    environment.readers[0].succeed("data:image/png;base64,AQ==");
    const capturedLateCallback = environment.images[0].onload;

    const newPromise = lifecycle.readImage(validInput, "component", 61);
    capturedLateCallback();

    assert.equal(environment.readers[1].abortCount, 0);
    assert.equal(typeof environment.readers[1].onload, "function");
    assert.equal(environment.timers.get(2).clearCount, 0);
    environment.readers[1].succeed("data:image/png;base64,Ag==");
    environment.images[1].onload();

    assert.deepEqual(await oldPromise, {
        selectionId: 60,
        succeeded: false,
        dataUrl: null
    });
    assert.deepEqual(await newPromise, {
        selectionId: 61,
        succeeded: true,
        dataUrl: "data:image/png;base64,Ag=="
    });
}

async function assertAcceptedBoundary(fileSize, width, height, selectionId) {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const input = {
        files: [{ size: fileSize, type: "image/png" }]
    };
    const dataUrl = "data:image/png;base64,AQ==";
    const promise = lifecycle.readImage(input, "component", selectionId);
    const reader = environment.readers[0];

    reader.succeed(dataUrl);
    const probe = environment.images[0];
    probe.naturalWidth = width;
    probe.naturalHeight = height;
    probe.onload();

    assert.deepEqual(await promise, {
        selectionId: selectionId,
        succeeded: true,
        dataUrl: dataUrl
    });
    assert.equal(reader.abortCount, 0);
    assert.equal(reader.onload, null);
    assert.equal(reader.onerror, null);
    assert.equal(reader.onabort, null);
    assert.equal(probe.onload, null);
    assert.equal(probe.onerror, null);
    assert.equal(probe.src, "");
    assert.deepEqual(probe.assignedSources, [dataUrl, ""]);
    assert.equal(environment.timers.get(1).clearCount, 1);
    assert.equal(lifecycle.cancelImageRead("component", selectionId), false);
}

async function maximumFileSizeIsAccepted() {
    await assertAcceptedBoundary(4 * 1024 * 1024, 1, 1, 70);
}

async function maximumWidthIsAccepted() {
    await assertAcceptedBoundary(10, 8192, 1, 71);
}

async function maximumHeightIsAccepted() {
    await assertAcceptedBoundary(10, 1, 8192, 72);
}

async function maximumPixelCountIsAccepted() {
    await assertAcceptedBoundary(10, 8000, 5000, 73);
}

async function oversizedFileIsRejectedBeforeReadAndSupersedesPriorWork() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const oldPromise = lifecycle.readImage(validInput, "component", 70);
    const oldReader = environment.readers[0];
    const oversizedInput = {
        files: [{
            size: imageLimits.maximumImageBytes + 1,
            type: "image/png"
        }]
    };

    const oversizedResult = await lifecycle.readImage(oversizedInput, "component", 71);

    assert.equal(oldReader.abortCount, 1);
    assert.equal(oldReader.onload, null);
    assert.equal(oldReader.onerror, null);
    assert.equal(oldReader.onabort, null);
    assert.equal(environment.timers.get(1).clearCount, 1);
    assert.equal(environment.readers.length, 1,
        "an oversized file must be rejected before FileReader construction");
    assert.deepEqual(await oldPromise, {
        selectionId: 70,
        succeeded: false,
        dataUrl: null
    });
    assert.deepEqual(oversizedResult, {
        selectionId: 71,
        succeeded: false,
        dataUrl: null
    });
}

async function unsupportedImageMimeTypeIsRejectedBeforeRead() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);

    const result = await lifecycle.readImage({
        files: [{ size: 10, type: "image/svg+xml" }]
    }, "component", 80);

    assert.equal(environment.readers.length, 0);
    assert.deepEqual(result, {
        selectionId: 80,
        succeeded: false,
        dataUrl: null
    });
}

async function overDimensionProbeFailsAndCleansImmediatelyAndIdempotently() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const promise = lifecycle.readImage(validInput, "component", 90);
    environment.readers[0].succeed("data:image/png;base64,AQ==");
    const probe = environment.images[0];
    probe.naturalWidth = imageLimits.maximumImageWidth + 1;
    probe.naturalHeight = 1;
    const capturedLoad = probe.onload;

    capturedLoad();

    assert.equal(probe.onload, null);
    assert.equal(probe.onerror, null);
    assert.equal(probe.src, "");
    assert.equal(environment.timers.get(1).clearCount, 1);
    assert.equal(lifecycle.cancelImageRead("component", 90), false);
    assert.deepEqual(await promise, {
        selectionId: 90,
        succeeded: false,
        dataUrl: null
    });

    capturedLoad();
    assert.deepEqual(probe.assignedSources, ["data:image/png;base64,AQ==", ""]);
    assert.equal(environment.timers.get(1).clearCount, 1);
}

async function overPixelCountProbeFailsAndCleansImmediately() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const promise = lifecycle.readImage(validInput, "component", 100);
    environment.readers[0].succeed("data:image/png;base64,AQ==");
    const probe = environment.images[0];
    probe.naturalWidth = 8000;
    probe.naturalHeight = 5001;

    probe.onload();

    assert.ok(probe.naturalWidth <= imageLimits.maximumImageWidth);
    assert.ok(probe.naturalHeight <= imageLimits.maximumImageHeight);
    assert.ok(probe.naturalWidth * probe.naturalHeight > imageLimits.maximumImagePixels);
    assert.equal(probe.onload, null);
    assert.equal(probe.onerror, null);
    assert.equal(probe.src, "");
    assert.equal(environment.timers.get(1).clearCount, 1);
    assert.deepEqual(await promise, {
        selectionId: 100,
        succeeded: false,
        dataUrl: null
    });
}

async function mismatchedDataUrlMediaTypeFailsBeforeProbe() {
    const environment = createEnvironment();
    const lifecycle = createImageLifecycle(environment);
    const promise = lifecycle.readImage(validInput, "component", 110);
    const reader = environment.readers[0];

    reader.succeed("data:image/webp;base64,AQ==");

    assert.equal(environment.images.length, 0);
    assert.equal(reader.onload, null);
    assert.equal(reader.onerror, null);
    assert.equal(reader.onabort, null);
    assert.equal(environment.timers.get(1).clearCount, 1);
    assert.deepEqual(await promise, {
        selectionId: 110,
        succeeded: false,
        dataUrl: null
    });
}

(async function run() {
    await pendingProbeIsImmediatelyCleanedWhenSuperseded();
    await invalidSelectionStillSupersedesLoadingReader();
    await timeoutCleanupOrdersAbortAndIsIdempotent();
    await explicitDisposalCancellationCleansOutstandingOperation();
    await separateOwnersDoNotCancelEachOthersWork();
    await capturedLateCallbackCannotCompleteSupersedingOperation();
    await maximumFileSizeIsAccepted();
    await maximumWidthIsAccepted();
    await maximumHeightIsAccepted();
    await maximumPixelCountIsAccepted();
    await oversizedFileIsRejectedBeforeReadAndSupersedesPriorWork();
    await unsupportedImageMimeTypeIsRejectedBeforeRead();
    await overDimensionProbeFailsAndCleansImmediatelyAndIdempotently();
    await overPixelCountProbeFailsAndCleansImmediately();
    await mismatchedDataUrlMediaTypeFailsBeforeProbe();
    console.log("site lifecycle harness: 15 tests passed");
})().catch(function (error) {
    console.error(error);
    process.exitCode = 1;
});
