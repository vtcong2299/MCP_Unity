# Hướng dẫn Unity MCP

Unity MCP nối Claude Code (hoặc agent khác) với Unity Editor đang mở. Bạn không gọi tool bằng tay:
bạn nói việc cần làm bằng tiếng Việt, Claude tự chọn tool, tự bật tool đang tắt và báo kết quả.

## Bắt đầu

1. Mở project trong Unity trước, rồi mới mở Claude Code ở thư mục project.
2. Lần đầu: vào **VTC > Unity MCP > Bridge**, bật công tắc ở góc trên trái cho tới khi hiện ONLINE, rồi bấm
   tên **Claude Code** để ghi `.mcp.json`. Các lần sau tự kết nối.
3. Trong Claude gõ `/mcp`: thấy **UNITY-MCP** ở trạng thái connected là dùng được.
4. Claude báo không kết nối được (ECONNREFUSED): Unity chưa mở hoặc server đang khởi động lại. Mở Unity,
   chờ vài giây rồi gõ `/mcp` và chọn reconnect.

Unity không biên dịch khi cửa sổ Editor không được focus. Claude báo đang chờ biên dịch quá lâu thì bấm
vào cửa sổ Unity một lần.

## Menu VTC > Unity MCP

| Menu | Chức năng | Cách dùng |
|---|---|---|
| Getting Started | Trang hướng dẫn nhanh | Mở khi mới cài |
| Bridge | Bật/tắt kết nối, xem agent đang chạy, ghi cấu hình cho từng agent | Góc trên trái: trạng thái và công tắc bật/tắt. Cột phải: agent đang chạy (ô cam là agent đang giữ Editor; nhiều phiên cùng một agent gộp thành một dòng `×N`, rê chuột để xem từng phiên). Cột trái: server (copy, đổi cổng khi tắt), Editor (ai giữ, link "giải phóng"), token, số tool bật (link "skills"), công tắc Hyper Testing (bật sẽ mở cửa sổ Hyper Testing để gõ xác nhận). Hàng dưới: bấm tên agent để ghi hoặc xoá cấu hình, gạch cam là đã cấu hình, chữ cam có chấm là cấu hình cũ, chuột phải để copy JSON. Nút `•••`: copy địa chỉ, đổi cổng, mức log, Skills, Hyper Testing, VFX Studio, log, file cấu hình, cài lại server, cập nhật, hướng dẫn. Chữ bị cắt thì rê chuột để xem đủ. Cửa sổ hẹp và cao (dock ở cột bên) thì danh sách agent xuống dưới |
| Skills | Danh sách tool, mỗi tool một công tắc | Bật tool hay dùng để Claude khỏi phải tự bật. Thanh dưới cùng cho biết số token mỗi lượt gọi. **Chỉ core** về bộ mặc định. Không nên **Bật hết** (khoảng 50k token mỗi lượt). Cửa sổ hẹp thì cột nhóm thu thành dãy biểu tượng, bộ lọc xuống dòng dưới ô tìm kiếm |
| Hyper Testing (Experimental) | Chạy nhiều Editor clone để test song song | Chỉ Windows, tốn nhiều RAM. Chỉ người dùng bật được |
| VFX Studio (Experimental) | Cửa sổ dựng và xem trước hiệu ứng particle | Dùng cùng các tool `vfx-*` |
| Server > Open Logs | Mở log của server | Khi kết nối lỗi |
| Server > Reinstall Binaries / Delete Binaries | Tải lại hoặc xoá file server | Khi server không chạy hoặc bị antivirus chặn |
| Server > Reset Config | Đưa cấu hình về mặc định | Khi cấu hình bị hỏng |
| Server > Launch MCP Inspector | Công cụ gỡ lỗi MCP | Cho người phát triển package |
| Server > Link Play Mode As Player | Cho agent nối vào game đang Play như một bản build | Thử tool runtime |
| Update Check | Kiểm tra bản mới | **Check Now** để kiểm tra ngay |

## Tool đang bật sẵn

| Tool | Chức năng | Ví dụ câu nói với Claude |
|---|---|---|
| `rql-query` | Đọc scene, prefab, asset, console bằng một câu truy vấn | "Liệt kê các object có Button trong scene", "Prefab nào dùng sprite Coin?" |
| `script-execute` | Chạy đoạn C# trong Editor | "Đổi tên tất cả object con của Canvas theo thứ tự", "Đếm số material dùng shader Standard" |
| `assets-refresh` | Làm mới AssetDatabase, biên dịch, báo lỗi theo file và dòng | "Sửa xong rồi, biên dịch và báo lỗi" |
| `console-get-logs` | Đọc log Console | "Console đang có lỗi gì?" |
| `editor-application-set-state` | Vào, thoát, tạm dừng Play | "Vào Play rồi xem có lỗi không" |
| `scene-open`, `scene-save` | Mở và lưu scene | "Mở scene VtcDemo" |
| `screenshot-game-view` | Chụp Game view | "Chụp màn hình game cho tôi xem" |
| `menu-execute` | Chạy hoặc tìm menu item | "Chạy menu VTC > Create KeyStore" |
| `unity-tool-list`, `tool-set-enabled-state` | Liệt kê, bật/tắt tool | "Bật tool build" |

## Tool tắt sẵn (Claude tự bật khi cần)

Tool tắt để mỗi lần gọi tốn ít token hơn. Bạn chỉ cần nói việc, Claude tự bật đúng tool.
Muốn bật lâu dài thì vào **VTC > Unity MCP > Skills**.

| Nhóm | Tool | Chức năng | Ví dụ câu nói |
|---|---|---|---|
| Truy vấn | `rql-mutate` | Sửa hàng loạt object, component, asset; Undo một lần | "Đặt mass = 2 cho mọi Rigidbody tên Enemy" |
| | `rql-schema` | Cú pháp truy vấn và thuộc tính của một kiểu | (Claude tự dùng) |
| Assets | `assets-copy`, `assets-move`, `assets-delete`, `assets-create-folder` | Chép, di chuyển, đổi tên (giữ GUID), xoá, tạo thư mục | "Chuyển các sprite UI vào Assets/Art/UI" |
| | `assets-material-create`, `assets-shader-get-data`, `assets-find-built-in` | Tạo material, đọc shader, tìm asset có sẵn của Unity | "Tạo material URP Lit màu đỏ" |
| Prefab | `assets-prefab-create`, `-open`, `-close`, `-instantiate` | Tạo prefab từ object, mở chế độ sửa prefab, đặt prefab vào scene | "Tạo prefab từ object Player" |
| Scene | `scene-create`, `scene-set-active`, `scene-unload`, `settings-build-scenes` | Tạo scene, đổi scene active, đóng scene, sửa danh sách Build Settings | "Thêm scene Game vào Build Settings sau Loading" |
| Animation | `animation-clip-get`, `-set-curve`, `-set-events`, `animation-controller-get`, `-edit` | Đọc và sửa clip, curve, event, Animator Controller | "Thêm state Jump và transition từ Idle khi trigger Jump" |
| Build | `build-start`, `build-status`, `build-cancel` | Build game (chạy nền), xem tiến độ, huỷ | "Build Android AAB" |
| Package | `package-add`, `package-remove`, `package-search` | Cài, gỡ, tìm package | "Cài DOTween", "Project đang cài những package nào?" |
| Test | `tests-run`, `tests-result` | Chạy Unity Test (EditMode/PlayMode) và xem kết quả | "Chạy test EditMode" |
| | `reflection-method-find`, `reflection-method-call` | Tìm và gọi bất kỳ hàm nào, kể cả private | "Gọi hàm ClearData của FastSaveData" |
| Play | `playtest` | Chạy kịch bản chơi trong `Docs/Playtest.md`: bấm nút bằng con trỏ, chụp ảnh, báo lỗi, trả lại save | "Playtest flow mua đồ" |
| | `watch` | Ghi lại lượt chơi của bạn trong Game view | "Ghi lại lúc tôi chơi rồi tóm tắt" |
| | `wait-for` | Chờ một log hoặc một giá trị static | (Claude tự dùng khi test) |
| Editor | `editor-application-get-state`, `editor-undo`, `editor-selection-set`, `game-view-size` | Trạng thái Editor, Undo/Redo, chọn object, đổi độ phân giải Game view | "Đặt Game view 1080x1920" |
| | `settings-tags`, `serialized-get`, `serialized-set` | Tag, layer, sorting layer; đọc và sửa ProjectSettings, ScriptableObject | "Thêm layer Enemy", "Đổi bundle version thành 12" |
| Rendering | `lighting-bake`, `lighting-environment-get/set`, `rendering-volume-get/set`, `rendering-features-list/set` | Bake ánh sáng, skybox, fog, post-processing, renderer feature URP | "Tắt Bloom trong Volume chính" |
| Physics | `physics-query`, `physics-simulate` | Raycast/overlap trong Edit mode, mô phỏng vài bước vật lý | "Object nào nằm dưới vị trí (0,10,0)?" |
| Profiler | `profiler-stats`, `profiler-memory`, `profiler-frame-debugger` | FPS, bộ nhớ, so sánh snapshot, Frame Debugger | "Chụp memory trước và sau khi mở shop rồi so sánh" |
| Hình ảnh | `screenshot-editor-window`, `screenshot-isolated` | Chụp một cửa sổ Editor, chụp riêng một object | "Chụp riêng prefab Sword" |
| UI Toolkit | `ui-inspect-*`, `uitoolkit-*` | Soi và sửa giao diện UI Toolkit (UXML/USS) | Ít dùng với uGUI |
| VFX | `vfx-apply`, `vfx-read`, `vfx-preview`, `vfx-control`, `vfx-texture`, `vfx-history` | Tạo, sửa, xem trước particle bằng spec JSON, lưu lịch sử phiên bản | "Làm hiệu ứng nổ coin nhỏ, xem trước" |
| Kiểm tra project | `project-audit` | Tìm script bị mất, reference bị mất, asset không dùng, ai đang dùng một asset (chỉ đọc) | "Prefab nào bị mất script?", "Sprite Coin được dùng ở đâu?" |
| | `asset-import` | Đọc, kiểm tra và sửa hàng loạt import setting của texture, audio, model cho mobile | "Kiểm tra texture trong Assets/Art có gì tốn RAM", "Đặt max size 1024 cho thư mục UI" |
| uGUI | `ugui-inspect` | Soi cây Canvas uGUI, báo text tràn, phần tử lọt ra ngoài, ngoài safe area, nút bị che, anchor sai | "Panel Shop có lỗi bố cục gì không?" |
| Game | `vtc-runtime` | Trạng thái lúc chạy của các gói VTC có trong project: UIPanel, FSM, pool, event, save; mở/đóng panel khi Play. Project thiếu gói nào thì báo `[not-installed]`, không lỗi | "Panel nào đang mở?", "Pool Bullet còn bao nhiêu object?" |
| | `play-control` | Lúc Play: đổi timeScale, chạy từng frame, giả lập phím, chạm vào một điểm trên màn hình | "Cho game chạy x5", "Bấm vào giữa màn hình" |
| Thử nghiệm | `hyper-testing` | Quản lý các Editor clone | Cần bật Hyper Testing trước |

## Mẹo dùng nhanh

- Nói kết quả mong muốn, không cần nói tên tool: "tìm và sửa lỗi console", "vào Play kiểm tra panel Shop".
- Sửa nhiều file `.cs` rồi mới biên dịch một lần. Tắt **VTC > Auto Reload Domain** nếu sửa code liên tục,
  bấm Ctrl+R khi cần biên dịch.
- Câu hỏi về code (class nằm đâu, ai gọi ai) Claude dùng Graphify; câu hỏi về scene, prefab, Inspector
  dùng Unity MCP.
- Tool có nhãn `ghi` hoặc `xoá được` trong cửa sổ Skills là tool sửa project. Commit git trước khi nhờ
  Claude sửa hàng loạt.
