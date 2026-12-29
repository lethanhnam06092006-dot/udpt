(() => {
  const state = {
    users: [],
    books: [],
    activeUserId: localStorage.getItem("library_active_user") || "",
    activeTab: "catalog",
    myStatusFilter: "",
    allStatusFilter: "",
    pollTimer: null
  };

  const $ = (id) => document.getElementById(id);

  function escapeHtml(value) {
    return String(value ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function formatDate(iso) {
    if (!iso) return "—";
    try {
      return new Intl.DateTimeFormat("vi-VN", {
        dateStyle: "short",
        timeStyle: "medium"
      }).format(new Date(iso));
    } catch {
      return iso;
    }
  }

  function toast(message, kind = "success") {
    const el = document.createElement("div");
    el.className = `toast ${kind}`;
    el.textContent = message;
    $("toast-container").appendChild(el);
    setTimeout(() => el.remove(), 4500);
  }

  async function apiFetch(path, options = {}) {
    const res = await fetch(path, {
      ...options,
      headers: {
        "Content-Type": "application/json",
        ...(options.headers || {})
      }
    });
    const text = await res.text();
    let data = null;
    try {
      data = text ? JSON.parse(text) : null;
    } catch {
      data = { message: text };
    }
    if (!res.ok) {
      const msg = data?.message || `Yêu cầu thất bại (${res.status})`;
      throw new Error(msg);
    }
    return { data, status: res.status, correlationId: res.headers.get("X-Correlation-ID") };
  }

  async function loadHealthAndStats() {
    try {
      const [{ data: health }, { data: stats }] = await Promise.all([
        apiFetch("/api/status"),
        apiFetch("/api/stats")
      ]);

      const pill = $("health-pill");
      const statusLower = (health?.status || "unhealthy").toLowerCase();
      pill.className = `health-pill ${statusLower}`;

      const pg = health?.checks?.postgres?.status === "Healthy" ? "DB OK" : "DB lỗi";
      const mq = health?.checks?.rabbitmq?.status === "Healthy" ? "MQ OK" : "MQ gián đoạn";
      $("health-text").textContent = `${pg} • ${mq}`;

      $("stat-books").textContent = stats.totalBooks;
      $("stat-copies").textContent = `${stats.availableCopies} / ${stats.totalCopies}`;
      $("stat-pending").textContent = stats.reservations.pending;
      $("stat-reserved").textContent = stats.reservations.reserved;
      $("stat-borrowed").textContent = stats.reservations.borrowed;
      $("stat-rejected").textContent = stats.reservations.rejected;
      $("stat-returned").textContent = stats.reservations.returned;

      if (stats.pendingOutbox > 0) {
        $("outbox-count").textContent = stats.pendingOutbox;
        $("outbox-banner").classList.remove("hidden");
      } else {
        $("outbox-banner").classList.add("hidden");
      }
    } catch {
      const pill = $("health-pill");
      pill.className = "health-pill unhealthy";
      $("health-text").textContent = "API không khả dụng";
    }
  }

  async function loadUsers() {
    const { data } = await apiFetch("/api/users");
    state.users = data || [];
    const select = $("active-user-select");
    select.innerHTML = state.users
      .map((u) => `<option value="${escapeHtml(u.id)}">${escapeHtml(u.fullName)} (${escapeHtml(u.studentCode)})</option>`)
      .join("");

    if (!state.activeUserId || !state.users.some((u) => u.id === state.activeUserId)) {
      state.activeUserId = state.users[0]?.id || "";
    }
    select.value = state.activeUserId;
    localStorage.setItem("library_active_user", state.activeUserId);
  }

  async function loadBooks() {
    const params = new URLSearchParams();
    const search = $("search-input").value.trim();
    const category = $("category-filter").value;
    const availableOnly = $("available-only").checked;
    if (search) params.set("search", search);
    if (category) params.set("category", category);
    if (availableOnly) params.set("availableOnly", "true");

    const { data } = await apiFetch(`/api/books${params.toString() ? "?" + params : ""}`);
    state.books = data || [];

    // Populate categories dropdown once with full distinct list when unfiltered
    if (!category && !search && !availableOnly) {
      const current = $("category-filter").value;
      const cats = [...new Set(state.books.map((b) => b.category))].sort();
      $("category-filter").innerHTML =
        `<option value="">Tất cả thể loại</option>` +
        cats.map((c) => `<option value="${escapeHtml(c)}">${escapeHtml(c)}</option>`).join("");
      $("category-filter").value = current;
    }

    const grid = $("books-grid");
    if (state.books.length === 0) {
      grid.innerHTML = `<div class="empty-state" style="grid-column:1/-1">Không tìm thấy sách phù hợp.</div>`;
      return;
    }

    grid.innerHTML = state.books
      .map((b) => {
        const copiesClass = b.availableCopies === 0 ? "empty" : b.availableCopies === 1 ? "low" : "ok";
        const copiesText = b.availableCopies === 0
          ? `Hết sách (0/${b.totalCopies})`
          : `Còn ${b.availableCopies}/${b.totalCopies} bản`;
        return `
          <article class="book-card">
            <div class="book-meta-top">
              <span class="category-tag">${escapeHtml(b.category)}</span>
              <span class="copies-pill ${copiesClass}">${escapeHtml(copiesText)}</span>
            </div>
            <h3 class="book-title">${escapeHtml(b.title)}</h3>
            <p class="book-author">${escapeHtml(b.author)} • ${escapeHtml(b.publishedYear)}</p>
            <div class="book-isbn">ISBN: ${escapeHtml(b.isbn)}</div>
            <div class="book-actions">
              <button class="btn ghost small" data-action="detail" data-id="${escapeHtml(b.id)}">Chi tiết</button>
              <button class="btn primary small" data-action="quick-reserve" data-id="${escapeHtml(b.id)}">Đặt mượn</button>
            </div>
          </article>`;
      })
      .join("");
  }

  async function openBookDetail(bookId) {
    try {
      const { data: b } = await apiFetch(`/api/books/${bookId}`);
      $("modal-book-title").textContent = b.title;
      $("reserve-book-id").value = b.id;
      $("reserve-note").value = "";
      $("modal-book-body").innerHTML = `
        <p style="margin-top:0">${escapeHtml(b.description || "Chưa có mô tả.")}</p>
        <div class="detail-grid">
          <div class="detail-item"><span>Tác giả</span><strong>${escapeHtml(b.author)}</strong></div>
          <div class="detail-item"><span>Thể loại</span><strong>${escapeHtml(b.category)}</strong></div>
          <div class="detail-item"><span>ISBN</span><strong class="mono">${escapeHtml(b.isbn)}</strong></div>
          <div class="detail-item"><span>Năm XB</span><strong>${escapeHtml(b.publishedYear)}</strong></div>
          <div class="detail-item"><span>Bản khả dụng / Tổng</span><strong>${b.availableCopies} / ${b.totalCopies}</strong></div>
          <div class="detail-item"><span>Yêu cầu đang xử lý / giữ / mượn</span><strong>${b.activeReservationsCount}</strong></div>
        </div>
        ${b.availableCopies === 0 ? `<p class="banner warning" style="margin-top:12px;margin-bottom:0">Hiện sách đang hết bản khả dụng. Nếu vẫn gửi yêu cầu, Worker sẽ kiểm tra và cập nhật trạng thái <strong>Rejected</strong>.</p>` : ""}
      `;
      $("book-modal").classList.remove("hidden");
    } catch (err) {
      toast(err.message, "error");
    }
  }

  async function submitReservation(bookId, note) {
    if (!state.activeUserId) {
      toast("Vui lòng chọn người dùng trước khi đặt mượn.", "warning");
      return;
    }
    try {
      const { data, correlationId } = await apiFetch("/api/reservations", {
        method: "POST",
        body: JSON.stringify({
          bookId,
          userId: state.activeUserId,
          note: note || null
        })
      });

      const queueNote = data.queuedForProcessing
        ? "Đã đưa vào RabbitMQ để Worker xử lý."
        : "RabbitMQ tạm gián đoạn — đã lưu vào Outbox để tự động gửi lại.";
      toast(`Đã gửi yêu cầu (${data.status}). ${queueNote} CID: ${(data.correlationId || correlationId || "").slice(0, 8)}`, data.queuedForProcessing ? "success" : "warning");

      $("book-modal").classList.add("hidden");
      await Promise.all([loadHealthAndStats(), loadBooks(), loadMyReservations(), loadAllReservations()]);
    } catch (err) {
      toast(err.message, "error");
    }
  }

  function renderReservationsTable(containerId, items, showUserColumn) {
    const container = $(containerId);
    if (!items || items.length === 0) {
      container.innerHTML = `<div class="empty-state">Chưa có yêu cầu đặt mượn nào.</div>`;
      return;
    }

    const rows = items
      .map((r) => {
        const actions = [];
        if (r.status === "Reserved") {
          actions.push(`<button class="btn secondary small" data-raction="borrow" data-id="${escapeHtml(r.id)}">Nhận sách</button>`);
        }
        if (r.status === "Borrowed") {
          actions.push(`<button class="btn primary small" data-raction="return" data-id="${escapeHtml(r.id)}">Trả sách</button>`);
        }

        const extra = r.rejectionReason
          ? `<div style="color:#b91c1c;font-size:0.8rem">${escapeHtml(r.rejectionReason)}</div>`
          : r.dueDate
            ? `<div style="font-size:0.8rem;color:#5c6662">Hạn trả: ${escapeHtml(formatDate(r.dueDate))}</div>`
            : r.expiresAt && r.status === "Reserved"
              ? `<div style="font-size:0.8rem;color:#5c6662">Giữ đến: ${escapeHtml(formatDate(r.expiresAt))}</div>`
              : r.note
                ? `<div style="font-size:0.8rem;color:#5c6662">Ghi chú: ${escapeHtml(r.note)}</div>`
                : "";

        return `
          <tr>
            <td>
              <strong>${escapeHtml(r.bookTitle)}</strong>
              <div class="mono">${escapeHtml(r.id)}</div>
            </td>
            ${showUserColumn ? `<td>${escapeHtml(r.userFullName)}<div class="mono">${escapeHtml(r.userStudentCode)}</div></td>` : ""}
            <td>
              <span class="badge ${escapeHtml(r.status)}">${escapeHtml(r.status)}</span>
              ${extra}
            </td>
            <td>
              <div>Gửi: ${escapeHtml(formatDate(r.requestedAt))}</div>
              ${r.processedAt ? `<div style="color:#5c6662;font-size:0.8rem">Xử lý: ${escapeHtml(formatDate(r.processedAt))}</div>` : ""}
              ${r.returnedAt ? `<div style="color:#15803d;font-size:0.8rem">Trả: ${escapeHtml(formatDate(r.returnedAt))}</div>` : ""}
            </td>
            <td class="mono">${escapeHtml(r.correlationId)}</td>
            <td>${actions.join(" ") || "—"}</td>
          </tr>`;
      })
      .join("");

    container.innerHTML = `
      <table>
        <thead>
          <tr>
            <th>Sách / Reservation ID</th>
            ${showUserColumn ? "<th>Người dùng</th>" : ""}
            <th>Trạng thái</th>
            <th>Thời gian</th>
            <th>Correlation ID</th>
            <th>Thao tác</th>
          </tr>
        </thead>
        <tbody>${rows}</tbody>
      </table>`;
  }

  async function loadMyReservations() {
    if (!state.activeUserId) return;
    const qs = state.myStatusFilter ? `?status=${encodeURIComponent(state.myStatusFilter)}` : "";
    const { data } = await apiFetch(`/api/users/${state.activeUserId}/reservations${qs}`);
    renderReservationsTable("my-reservations-list", data, false);
  }

  async function loadAllReservations() {
    const qs = state.allStatusFilter ? `?status=${encodeURIComponent(state.allStatusFilter)}` : "";
    const { data } = await apiFetch(`/api/reservations${qs}`);
    renderReservationsTable("all-reservations-list", data, true);
  }

  async function transitionReservation(id, action) {
    try {
      const { data } = await apiFetch(`/api/reservations/${id}/${action}`, { method: "POST" });
      toast(`Đã cập nhật sang trạng thái ${data.status}.`, "success");
      await Promise.all([loadHealthAndStats(), loadBooks(), loadMyReservations(), loadAllReservations()]);
    } catch (err) {
      toast(err.message, "error");
    }
  }

  async function lookupReservationById() {
    const id = $("lookup-id-input").value.trim();
    const box = $("lookup-result");
    if (!id) {
      box.classList.add("hidden");
      return;
    }
    try {
      const { data: r } = await apiFetch(`/api/reservations/${encodeURIComponent(id)}`);
      box.className = "lookup-card";
      box.innerHTML = `
        <div style="display:flex;justify-content:space-between;align-items:center;gap:12px;flex-wrap:wrap">
          <div>
            <strong>${escapeHtml(r.bookTitle)}</strong> — ${escapeHtml(r.userFullName)} (${escapeHtml(r.userStudentCode)})
            <div class="mono">ID: ${escapeHtml(r.id)} • CID: ${escapeHtml(r.correlationId)}</div>
          </div>
          <span class="badge ${escapeHtml(r.status)}">${escapeHtml(r.status)}</span>
        </div>`;
    } catch (err) {
      box.className = "banner warning";
      box.textContent = err.message;
    }
  }

  function switchTab(tabName) {
    state.activeTab = tabName;
    document.querySelectorAll(".tab").forEach((b) => b.classList.toggle("active", b.dataset.tab === tabName));
    document.querySelectorAll(".tab-panel").forEach((p) => p.classList.toggle("active", p.id === `tab-${tabName}`));
    if (tabName === "catalog") loadBooks();
    if (tabName === "my-reservations") loadMyReservations();
    if (tabName === "all-reservations") loadAllReservations();
  }

  function bindEvents() {
    document.querySelectorAll(".tab").forEach((btn) =>
      btn.addEventListener("click", () => switchTab(btn.dataset.tab))
    );

    $("active-user-select").addEventListener("change", (e) => {
      state.activeUserId = e.target.value;
      localStorage.setItem("library_active_user", state.activeUserId);
      loadMyReservations();
    });

    let searchTimer;
    $("search-input").addEventListener("input", () => {
      clearTimeout(searchTimer);
      searchTimer = setTimeout(loadBooks, 200);
    });
    $("category-filter").addEventListener("change", loadBooks);
    $("available-only").addEventListener("change", loadBooks);
    $("btn-refresh-catalog").addEventListener("click", () => Promise.all([loadHealthAndStats(), loadBooks()]));
    $("btn-refresh-mine").addEventListener("click", () => Promise.all([loadHealthAndStats(), loadMyReservations()]));
    $("btn-refresh-all").addEventListener("click", () => Promise.all([loadHealthAndStats(), loadAllReservations()]));
    $("all-status-filter").addEventListener("change", (e) => {
      state.allStatusFilter = e.target.value;
      loadAllReservations();
    });
    $("btn-lookup-id").addEventListener("click", lookupReservationById);

    $("my-status-chips").addEventListener("click", (e) => {
      const chip = e.target.closest(".chip");
      if (!chip) return;
      state.myStatusFilter = chip.dataset.status;
      document.querySelectorAll("#my-status-chips .chip").forEach((c) => c.classList.toggle("active", c === chip));
      loadMyReservations();
    });

    $("books-grid").addEventListener("click", (e) => {
      const btn = e.target.closest("button[data-action]");
      if (!btn) return;
      const { action, id } = btn.dataset;
      if (action === "detail") openBookDetail(id);
      if (action === "quick-reserve") openBookDetail(id);
    });

    document.body.addEventListener("click", (e) => {
      const closeTarget = e.target.closest("[data-close-modal]")?.dataset.closeModal;
      if (closeTarget) $(closeTarget).classList.add("hidden");

      const rbtn = e.target.closest("button[data-raction]");
      if (rbtn) transitionReservation(rbtn.dataset.id, rbtn.dataset.raction);
    });

    $("reserve-form").addEventListener("submit", async (e) => {
      e.preventDefault();
      await submitReservation($("reserve-book-id").value, $("reserve-note").value.trim());
    });

    $("btn-open-add-book").addEventListener("click", () => {
      $("add-book-form").reset();
      $("add-book-modal").classList.remove("hidden");
    });

    $("add-book-form").addEventListener("submit", async (e) => {
      e.preventDefault();
      const fd = new FormData(e.target);
      try {
        await apiFetch("/api/books", {
          method: "POST",
          body: JSON.stringify({
            isbn: fd.get("isbn"),
            title: fd.get("title"),
            author: fd.get("author"),
            category: fd.get("category"),
            publishedYear: Number(fd.get("publishedYear")) || 2025,
            description: fd.get("description"),
            totalCopies: Number(fd.get("totalCopies")) || 0
          })
        });
        $("add-book-modal").classList.add("hidden");
        toast("Đã thêm sách mới thành công.", "success");
        await Promise.all([loadHealthAndStats(), loadBooks()]);
      } catch (err) {
        toast(err.message, "error");
      }
    });
  }

  function startAutoRefresh() {
    clearInterval(state.pollTimer);
    state.pollTimer = setInterval(async () => {
      if (!$("auto-refresh-toggle").checked) return;
      await loadHealthAndStats();
      if (state.activeTab === "catalog") await loadBooks();
      if (state.activeTab === "my-reservations") await loadMyReservations();
      if (state.activeTab === "all-reservations") await loadAllReservations();
    }, 2500);
  }

  async function init() {
    bindEvents();
    try {
      await loadUsers();
      await Promise.all([loadHealthAndStats(), loadBooks(), loadMyReservations(), loadAllReservations()]);
    } catch (err) {
      toast(err.message, "error");
    }
    startAutoRefresh();
  }

  init();
})();
