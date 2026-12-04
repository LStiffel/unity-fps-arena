mergeInto(LibraryManager.library, {
  // True while the browser really holds the pointer lock on the page. Cursor.lockState can't tell:
  // on the web it reads Locked as soon as a lock is requested, before the click that grants it.
  FPS_IsPointerLocked: function () {
    return document.pointerLockElement ? 1 : 0;
  }
});
