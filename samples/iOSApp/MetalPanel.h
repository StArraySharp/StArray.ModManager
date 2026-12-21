#import <CoreText/CoreText.h>
#import <MetalKit/MetalKit.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#include "imgui.h"
#include <string>
#include "backends/imgui_impl_metal.h"

static void Key(ImGuiKey key)
{
    ImGui::GetIO().AddKeyEvent(key, true);
    ImGui::GetIO().AddKeyEvent(key, false);
}

@interface ManagerViewController : UIViewController <MTKViewDelegate, UITextFieldDelegate, UIDocumentPickerDelegate>
@property(nonatomic, strong) MTKView *canvas;
@property(nonatomic, strong) id<MTLCommandQueue> queue;
@property(nonatomic, strong) UITextField *input;
@property(nonatomic, copy) NSString *root;
@property(nonatomic, copy) NSString *pendingFile;
@property(nonatomic, copy) NSString *failure;
@property(nonatomic) BOOL running;
@property(nonatomic) BOOL prepareManager;
@property(nonatomic) BOOL scrolling;
@property(nonatomic) CFTimeInterval previous;
@end

@implementation ManagerViewController
- (void)viewDidLoad
{
    [super viewDidLoad];
    self.view.backgroundColor = [UIColor colorWithRed:.065 green:.075 blue:.14 alpha:1];
    NSURL *documents = [NSFileManager.defaultManager URLsForDirectory:NSDocumentDirectory inDomains:NSUserDomainMask].firstObject;
    self.root = [documents URLByAppendingPathComponent:@"StArray.ModManager" isDirectory:YES].path;
    id<MTLDevice> device = MTLCreateSystemDefaultDevice();
    self.queue = [device newCommandQueue];
    self.canvas = [[MTKView alloc] initWithFrame:CGRectZero device:device];
    self.canvas.clearColor = MTLClearColorMake(.065,.075,.14,1);
    self.canvas.translatesAutoresizingMaskIntoConstraints = NO;
    [self.view addSubview:self.canvas];
    UILayoutGuide *safe = self.view.safeAreaLayoutGuide;
    [NSLayoutConstraint activateConstraints:@[
        [self.canvas.topAnchor constraintEqualToAnchor:safe.topAnchor],
        [self.canvas.bottomAnchor constraintEqualToAnchor:self.view.keyboardLayoutGuide.topAnchor],
        [self.canvas.leftAnchor constraintEqualToAnchor:safe.leftAnchor],
        [self.canvas.rightAnchor constraintEqualToAnchor:safe.rightAnchor]
    ]];

    self.input = [[UITextField alloc] initWithFrame:CGRectMake(0,0,2,2)];
    self.input.delegate = self;
    self.input.text = @" ";
    self.input.alpha = .01;
    self.input.autocorrectionType = UITextAutocorrectionTypeNo;
    self.input.autocapitalizationType = UITextAutocapitalizationTypeNone;
    self.input.returnKeyType = UIReturnKeyDone;
    [self.input addTarget:self action:@selector(commitText) forControlEvents:UIControlEventEditingChanged];
    [self.view addSubview:self.input];

    if (!ImGui::GetCurrentContext()) {
        IMGUI_CHECKVERSION();
        ImGui::CreateContext();
        ImGuiIO &io = ImGui::GetIO();
        [NSFileManager.defaultManager createDirectoryAtPath:self.root withIntermediateDirectories:YES attributes:nil error:nil];
        static const std::string iniPath([self.root stringByAppendingPathComponent:@"imgui.ini"].fileSystemRepresentation);
        io.IniFilename = iniPath.c_str();
        io.ConfigErrorRecoveryEnableAssert = false;
        // Merge the installed Chinese font when iOS exposes a readable font URL.
        io.FontDefault = io.Fonts->AddFontDefault();
        CTFontRef font = CTFontCreateWithName(CFSTR("PingFangSC-Regular"), 16, nullptr);
        if (font) {
            NSURL *url = CFBridgingRelease(CTFontCopyAttribute(font, kCTFontURLAttribute));
            if (url.isFileURL && [NSFileManager.defaultManager isReadableFileAtPath:url.path]) {
                ImFontConfig config;
                config.MergeMode = true;
                io.Fonts->AddFontFromFileTTF(url.fileSystemRepresentation, 16, &config);
            }
            CFRelease(font);
        }
        ImGui::StyleColorsDark();
        ImGui::GetStyle().FontSizeBase = 16;
        ImGui_ImplMetal_Init(device);
    }
    self.canvas.delegate = self;
}

- (void)commitText
{
    if (self.input.markedTextRange) return;
    NSString *text = self.input.text;
    if (!text.length) Key(ImGuiKey_Backspace);
    else {
        if ([text hasPrefix:@" "]) text = [text substringFromIndex:1];
        ImGui::GetIO().AddInputCharactersUTF8(text.UTF8String);
    }
    self.input.text = @" ";
}

- (BOOL)textFieldShouldReturn:(UITextField *)field
{
    Key(ImGuiKey_Enter);
    [field resignFirstResponder];
    return NO;
}

- (void)touchesBegan:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    CGPoint p = [touches.anyObject locationInView:self.canvas];
    ImGuiIO &io = ImGui::GetIO();
    self.scrolling = NO;
    io.AddMouseSourceEvent(ImGuiMouseSource_TouchScreen);
    io.AddMousePosEvent(p.x, p.y);
    io.AddMouseButtonEvent(0, true);
}

- (void)touchesMoved:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    UITouch *touch = touches.anyObject;
    CGPoint p = [touch locationInView:self.canvas];
    CGFloat dy = p.y - [touch previousLocationInView:self.canvas].y;
    ImGuiIO &io = ImGui::GetIO();
    io.AddMousePosEvent(p.x, p.y);
    if (!self.scrolling && !ImGui::IsAnyItemActive() && fabs(dy) > 1) {
        io.AddMouseButtonEvent(0, false);
        self.scrolling = YES;
    }
    if (self.scrolling) io.AddMouseWheelEvent(0, dy / 80);
}

- (void)touchesEnded:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    ImGui::GetIO().AddMouseButtonEvent(0, false);
    ImGui::GetIO().AddMousePosEvent(-FLT_MAX, -FLT_MAX);
}

- (void)touchesCancelled:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    ImGui::GetIO().AddMousePosEvent(-FLT_MAX, -FLT_MAX);
    ImGui::GetIO().AddMouseButtonEvent(0, false);
}

- (void)documentPicker:(UIDocumentPickerViewController *)controller didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls
{
    self.pendingFile = urls.firstObject.path;
}

- (void)drawPanel
{
    ImVec2 size = ImGui::GetIO().DisplaySize;
    ImGui::SetNextWindowPos({0,0});
    ImGui::SetNextWindowSize(size);
    if (self.running) {
        char *reply = invokeManager(self.root.fileSystemRepresentation, self.pendingFile.fileSystemRepresentation);
        self.pendingFile = nil;
        if (reply == (char *)1) {
            UIDocumentPickerViewController *picker = [[UIDocumentPickerViewController alloc]
                initForOpeningContentTypes:@[UTTypeData] asCopy:YES];
            picker.delegate = self;
            [self presentViewController:picker animated:YES completion:nil];
        } else if (reply) {
            self.failure = [NSString stringWithUTF8String:reply];
            freeReply(reply);
            self.running = NO;
        }
        return;
    }
    ImGui::Begin("Launch", nullptr, ImGuiWindowFlags_NoDecoration | ImGuiWindowFlags_NoMove);
    ImGui::Dummy({0, size.y * .18f});
    ImGui::TextColored({.66f,.65f,1,1}, "STARRAY   /   iOS ARM64");
    ImGui::Separator();
    ImGui::TextUnformatted("Mod Manager");
    ImGui::Spacing();
    if (self.failure) {
        ImGui::TextWrapped("%s", self.failure.UTF8String);
        ImGui::TextWrapped("Restart the app after checking JIT and runtime files.");
    } else {
        ImGui::TextWrapped("Enable JIT for this app before starting CoreCLR.");
        ImGui::PushStyleColor(ImGuiCol_Button, ImVec4(.32f,.30f,.75f,1));
        if (ImGui::Button("Start after enabling JIT", {-1, 50})) {
            self.failure = InitializeManager();
            self.prepareManager = !self.failure;
        }
        ImGui::PopStyleColor();
    }
    ImGui::End();
}

- (void)mtkView:(MTKView *)view drawableSizeWillChange:(CGSize)size {}

- (void)drawInMTKView:(MTKView *)view
{
    CGSize size = view.bounds.size;
    if (size.width <= 0 || size.height <= 0 || view.window.windowScene.activationState != UISceneActivationStateForegroundActive) return;
    MTLRenderPassDescriptor *pass = view.currentRenderPassDescriptor;
    id<CAMetalDrawable> drawable = view.currentDrawable;
    if (!pass || !drawable) return;
    CFTimeInterval now = CACurrentMediaTime();
    ImGuiIO &io = ImGui::GetIO();
    io.DeltaTime = self.previous ? fmin(.1, now - self.previous) : 1.f / 60;
    self.previous = now;
    io.DisplaySize = {(float)size.width, (float)size.height};
    io.DisplayFramebufferScale = {(float)(view.drawableSize.width / size.width), (float)(view.drawableSize.height / size.height)};
    if (self.prepareManager) {
        self.prepareManager = NO;
        char *error = invokeManager(self.root.fileSystemRepresentation, nullptr);
        if (error) {
            self.failure = [NSString stringWithUTF8String:error];
            freeReply(error);
        } else self.running = YES;
    }
    ImGui_ImplMetal_NewFrame(pass);
    ImGui::NewFrame();
    [self drawPanel];
    ImGui::Render();
    if (io.WantTextInput && !self.input.isFirstResponder) [self.input becomeFirstResponder];
    if (!io.WantTextInput && self.input.isFirstResponder) [self.input resignFirstResponder];
    id<MTLCommandBuffer> buffer = [self.queue commandBuffer];
    id<MTLRenderCommandEncoder> encoder = [buffer renderCommandEncoderWithDescriptor:pass];
    ImGui_ImplMetal_RenderDrawData(ImGui::GetDrawData(), buffer, encoder);
    [encoder endEncoding];
    [buffer presentDrawable:drawable];
    [buffer commit];
}
@end
